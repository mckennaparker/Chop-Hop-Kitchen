using System;
using System.Collections.Generic;
using UnityEngine;

// Owns the song clock and audio playback, judges player actions against the chart,
// and moves tickets through Queued -> Active -> Done.
[DefaultExecutionOrder(-100)] // update SongTime before any other script reads it this frame
[RequireComponent(typeof(AudioSource))]
public class Conductor : MonoBehaviour
{
    [Header("Song")]
    [SerializeField] TextAsset chartFile;
    [SerializeField] AudioClip music;
    [SerializeField] double leadIn = 2.0; // seconds of silence before the music starts; the clock (and tickets) run during it

    [Header("Debug")]
    [Tooltip("Beat to start playback from (after the lead-in). Tickets that start before it are skipped. Leave at 0 for normal play.")]
    [SerializeField] double startBeat = 0;

    // per-song sound played whenever the player performs an action (e.g. a kick for Chop)
    [Serializable]
    public class ActionSound
    {
        public ActionType type;
        public AudioClip clip;
        [Range(0f, 1f)] public float volume = 1f;
    }

    [Header("Sound Effects")]
    [SerializeField] List<ActionSound> actionSounds = new();

    [Header("Judging")]
    [SerializeField] double tolerance = 0.1;      // seconds allowed on either side of a note's time
    [SerializeField] double perfectWindow = 0.05;  // hits this close to the beat count as Perfect
    [Header("Swipes")]
    [Tooltip("A swipe counts whenever the player does it: from the moment the order's earlier steps (its chops) are all done, through the next order's chopping, until the next order's own swipe is due. Off = only within Swipe Early / Late Beats of its beat.")]
    [SerializeField] bool swipeAnytime = true;
    [Tooltip("Swipes get a wide window, so the player has ample time: up to this many beats early, but never before the order's previous step (the chopping has to be done first).")]
    [SerializeField] double swipeEarlyBeats = 2;
    [Tooltip("...and up to this many beats late, but closing Swipe Clearance seconds before the next order's first step (its cuttables replace the board).")]
    [SerializeField] double swipeLateBeats = 2;
    [Tooltip("Seconds before the next order's first step that a late swipe window always closes.")]
    [SerializeField] double swipeClearance = 0.4;
    [Tooltip("Swipes this close to the beat count as Perfect; anything else in the window is Good.")]
    [SerializeField] double swipePerfectWindow = 0.05;

    [Header("Finishers (flip, smack, flick)")]
    [Tooltip("Seconds allowed on either side of a finishing move: they're whole-arm gestures, harder to time to the frame than a chop.")]
    [SerializeField] double finisherTolerance = 0.2;
    [Tooltip("Finishers this close to the beat count as Perfect.")]
    [SerializeField] double finisherPerfectWindow = 0.07;

    [Header("Hold notes (stir)")]
    [Tooltip("A hold note opens this many seconds before its start: already doing the action then counts as starting on time.")]
    [SerializeField] double holdStartWindow = 0.3;
    [Tooltip("Holds joined this close to the beat (and kept up for at least Hold Perfect Coverage) count as Perfect.")]
    [SerializeField] double holdPerfectWindow = 0.12;
    [Tooltip("How long the action may drop out and still count as kept up.")]
    [SerializeField] double holdBreakGrace = 0.3;
    [Tooltip("Fraction of a hold note the player must perform the action for, for it to count. They can join a note already in progress, or drop out and pick it back up.")]
    [SerializeField, Range(0f, 1f)] float holdMinCoverage = 0.5f;
    [Tooltip("Fraction of the note needed for a Perfect.")]
    [SerializeField, Range(0f, 1f)] float holdPerfectCoverage = 0.9f;
    [Tooltip("The hold is completed this many seconds before its end, so letting go right on the end beat still counts.")]
    [SerializeField] double holdEndLeeway = 0.08;

    [Header("Tickets")]
    [SerializeField] double queueLeadBeats = 8;  // how early a ticket appears on the rail
    [SerializeField] double activeLeadBeats = 2; // how early it expands into a lane
    [Tooltip("Beats after a ticket's last note before it counts as finished (and TicketFinished fires), so the player has time to complete the final action before the next items spawn.")]
    [SerializeField] double finishLeewayBeats = 1;

    public Song Song { get; private set; }
    public double SongTime { get; private set; }   // seconds since song start; negative during the lead-in
    public double VisualTime { get; private set; } // smoothed SongTime; use for anything that moves on screen
    public double SongBeat => SongTime / Song.SecondsPerBeat;
    public double VisualBeat => VisualTime / Song.SecondsPerBeat;
    public bool IsPlaying { get; private set; }
    // while set, the song doesn't end on its own even when every order is done (the tutorial adds orders as it
    // goes and decides itself when it's over). StopSong still ends it.
    public bool HoldOpen { get; set; }
    public TextAsset ChartFile => chartFile;
    public AudioClip Music => music;

    [Tooltip("Seconds after the music ends (and every order is done) before the song counts as over.")]
    [SerializeField] double endPadding = 1.5;

    public event Action SongStarted;           // fired by PlaySong, after progress is reset
    public event Action SongEnded;             // the music has finished and every order is done (or StopSong)
    public event Action<Note, double> NoteHit; // note, delta in seconds (+ = late)
    public event Action<Note> NoteMissed;
    public event Action<Note> HoldStarted;     // a hold note was begun in time; NoteHit/NoteMissed follow when it ends
    public event Action<Ticket> TicketQueued, TicketActivated, TicketFinished;
    public event Action<ActionType, bool> ActionPerformed; // every tap/swipe action the player does, and whether it hit a note

    AudioSource source;
    AudioSource sfxSource; // separate from the music source so Stop()/clip swaps never cut effects
    double dspStart;
    int firstPending;          // index of earliest note that hasn't been judged yet
    int nextTicketToQueue;     // index of next ticket to put on the rail
    int nextTicketToActivate;  // index of next ticket to expand
    int nextTicketToFinish;    // index of next ticket waiting to be marked Done

    // held-action input, reported every frame by whatever performs it (StirDetector, debug keys)
    static readonly int ActionCount = Enum.GetValues(typeof(ActionType)).Length;
    readonly int[] holdReportFrame = new int[ActionCount];
    readonly double[] holdReportTime = new double[ActionCount];
    readonly double[] holdBeganTime = new double[ActionCount]; // when the current unbroken run of the action began
    double lastHoldUpdate; // SongTime at the previous UpdateHolds

    // audio is always scheduled at least this far ahead so PlayScheduled can hit dspStart exactly,
    // even when leadIn is 0
    const double ScheduleBuffer = 0.1;

    // exact time right now, independent of when this frame's Update ran
    double Now => AudioSettings.dspTime - dspStart;

    void Awake()
    {
        source = GetComponent<AudioSource>();
        source.playOnAwake = false;

        sfxSource = gameObject.AddComponent<AudioSource>();
        sfxSource.playOnAwake = false;
        sfxSource.outputAudioMixerGroup = source.outputAudioMixerGroup;

        Song = ChartLoader.Load(chartFile);
        if (Song == null) enabled = false; // error already logged; Start won't run
        else SetHitWindows();
    }

    void Start()
    { 
    }
    // => PlaySong();

    void Update()
    {
        if (!IsPlaying) return;

        SongTime = Now;
        UpdateVisualTime();
        UpdateTickets();
        UpdateHolds();
        ExpireMissedNotes();
        FinishTickets();
        CheckSongEnd();
    }

    // over once the music has played out and the last order is done
    void CheckSongEnd()
    {
        if (HoldOpen) return;
        if (nextTicketToFinish < Song.tickets.Count) return;
        double musicEnd = music != null ? music.length - Song.offset : 0.0;
        double lastOrder = Song.tickets.Count > 0 ? Song.tickets[^1].endTime + finishLeewayBeats * Song.SecondsPerBeat : 0.0;
        if (SongTime < Math.Max(musicEnd, lastOrder) + endPadding) return;
        StopSong();
    }

    // stops the song where it is (the music too) and fires SongEnded
    public void StopSong()
    {
        if (!IsPlaying) return;
        IsPlaying = false;
        source.Stop();
        SongEnded?.Invoke();
    }

    // Swaps in another chart (and its music) for the next PlaySong, e.g. from the song select menu.
    // Returns false (and keeps the current song) if the chart can't be used.
    public bool LoadSong(TextAsset chart, AudioClip clip)
    {
        Song loaded = ChartLoader.Load(chart);
        if (loaded == null) return false;

        if (IsPlaying)
        {
            IsPlaying = false;
            source.Stop();
        }
        chartFile = chart;
        music = clip;
        Song = loaded;
        SetHitWindows();
        enabled = true;
        return true;
    }

    // dspTime only advances once per audio buffer (~10-20 ms steps), which makes scrolling stutter.
    // VisualTime advances every frame and is pulled back toward the audio clock.
    void UpdateVisualTime()
    {
        double dt = Time.unscaledDeltaTime;
        VisualTime += dt;

        double error = SongTime - VisualTime;
        if (Math.Abs(error) > 0.05) VisualTime = SongTime;   // big jump (hitch, restart): snap
        else VisualTime += error * Math.Min(1.0, dt * 10.0); // small drift: ease back
    }

    // earliest unjudged note matching `match` that's due within `maxAheadSeconds`, or null
    public Note PeekNext(Predicate<Note> match, double maxAheadSeconds)
    {
        if (!IsPlaying) return null;

        for (int i = firstPending; i < Song.notes.Count; i++)
        {
            Note note = Song.notes[i];
            if (note.time - SongTime > maxAheadSeconds) break;
            if (!note.judged && match(note)) return note;
        }
        return null;
    }

    // begins (or restarts) playback of the song from startBeat (normally the top)
    public void PlaySong()
    {
        Song.ResetProgress();
        firstPending = nextTicketToQueue = nextTicketToActivate = nextTicketToFinish = 0;
        for (int i = 0; i < ActionCount; i++)
        {
            holdReportFrame[i] = int.MinValue;
            holdReportTime[i] = double.NegativeInfinity;
            holdBeganTime[i] = double.NegativeInfinity;
        }

        double startTime = Math.Max(0.0, startBeat) * Song.SecondsPerBeat;
        SkipTicketsBefore(startTime);

        source.Stop();
        source.clip = music;
        // song time t is (t + offset) into the music: the chart's beat 0 can fall partway into the clip
        double clipStart = Math.Max(0.0, startTime + Song.offset);
        if (music != null)
            source.timeSamples = Math.Clamp((int)(clipStart * music.frequency), 0, music.samples - 1);

        // the music starts (at clipStart into the clip) after the lead-in; dspStart is when song time 0
        // would have been, so SongTime reads clipStart - offset at the moment the audio begins
        double musicStartDsp = AudioSettings.dspTime + ScheduleBuffer + leadIn;
        dspStart = musicStartDsp - (clipStart - Song.offset);
        source.PlayScheduled(musicStartDsp);

        SongTime = VisualTime = Now; // negative for the whole lead-in
        lastHoldUpdate = SongTime;
        IsPlaying = true;
        SongStarted?.Invoke();

        // tickets early enough to already be Queued/Active at the start of the lead-in appear immediately
        UpdateTickets();
    }

    // debug start: tickets that begin before startTime are silently marked done (no hit/miss events)
    // so the song picks up cleanly at the first whole ticket at or after startTime
    void SkipTicketsBefore(double startTime)
    {
        if (startTime <= 0) return;

        var tickets = Song.tickets;
        while (nextTicketToQueue < tickets.Count && tickets[nextTicketToQueue].startTime < startTime)
        {
            Ticket t = tickets[nextTicketToQueue++];
            t.state = TicketState.Done;
            foreach (Note note in t.notes) note.judged = true;
        }
        nextTicketToActivate = nextTicketToFinish = nextTicketToQueue;
        // firstPending stays 0; ExpireMissedNotes/RegisterAction already step over judged notes
    }

    // called whenever the player performs an action; swipes also say which way they went
    // (a swipe the wrong way doesn't count). Returns true if it hit an unjudged note of that type
    // (and direction) within its tolerance window.
    public bool RegisterAction(ActionType type, SwipeDirection direction = SwipeDirection.None)
    {
        if (!IsPlaying) return false;
        PlayActionSound(type); // feedback for every action, hit or not
        double now = Now;

        for (int i = firstPending; i < Song.notes.Count; i++)
        {
            Note note = Song.notes[i];
            double delta = now - note.time;

            if (delta < -maxEarlyWindow) break; // this and all later notes are too far ahead
            if (note.judged || note.IsHold || note.type != type || note.direction != direction) continue; // holds are judged by UpdateHolds
            if (delta < -note.earlyWindow || delta > note.lateWindow) continue;
            if (note.IsSwipe && swipeAnytime && !EarlierStepsJudged(note)) continue; // still chopping

            Judge(note, true, delta, PerfectWindow(note));
            ActionPerformed?.Invoke(type, true);
            return true;
        }

        ActionPerformed?.Invoke(type, false);
        return false;
    }

    double PerfectWindow(Note note) => note.IsSwipe ? swipePerfectWindow : note.type.IsFinisher() ? finisherPerfectWindow : perfectWindow;
    double maxEarlyWindow; // the widest early window of any note

    // how early / late each tap note can be hit: `tolerance` either side, swipes much wider (see swipeEarlyBeats)
    void SetHitWindows()
    {
        double spb = Song.SecondsPerBeat;
        maxEarlyWindow = tolerance;
        for (int t = 0; t < Song.tickets.Count; t++)
        {
            Ticket ticket = Song.tickets[t];
            double nextStart = t + 1 < Song.tickets.Count ? Song.tickets[t + 1].startTime : double.MaxValue;
            for (int i = 0; i < ticket.notes.Count; i++)
            {
                Note note = ticket.notes[i];
                note.earlyWindow = note.lateWindow = note.type.IsFinisher() ? Math.Max(tolerance, finisherTolerance) : tolerance;
                maxEarlyWindow = Math.Max(maxEarlyWindow, note.earlyWindow);
                if (!note.IsSwipe) continue;

                double previous = i > 0 ? ticket.notes[i - 1].time : double.MinValue;
                if (swipeAnytime)
                {
                    // opens once the previous step is done (RegisterAction checks), which can be a hit up to
                    // `tolerance` early; the first step of an order opens when its ticket expands into a lane
                    double opens = i > 0 ? previous - tolerance : ticket.startTime - activeLeadBeats * spb;
                    // stays open through the next order's chopping (its pieces stay on the board), until that
                    // order's own swipe is due
                    double nextSwipe = NextSwipeTime(t + 1);
                    double closes = nextSwipe != double.MaxValue ? nextSwipe - tolerance
                                  : note.time + AnytimeLastLateBeats * spb;
                    if (nextStart != double.MaxValue) closes = Math.Max(closes, nextStart - swipeClearance);
                    note.earlyWindow = Math.Max(note.time - opens, Math.Min(tolerance, 0.05));
                    note.lateWindow = Math.Max(closes - note.time, tolerance);
                }
                else
                {
                    note.earlyWindow = Math.Max(Math.Min(swipeEarlyBeats * spb, note.time - previous - 0.05), Math.Min(tolerance, 0.05));
                    note.lateWindow = Math.Max(Math.Min(swipeLateBeats * spb, nextStart - swipeClearance - note.time), tolerance);
                }
                maxEarlyWindow = Math.Max(maxEarlyWindow, note.earlyWindow);
            }
        }
    }

    const double AnytimeLastLateBeats = 8; // the song's last order has no next one to close its swipe window

    // beat time of the first swipe in tickets from `from` on (MaxValue if none)
    double NextSwipeTime(int from)
    {
        for (int t = from; t < Song.tickets.Count; t++)
            foreach (Note n in Song.tickets[t].notes)
                if (n.IsSwipe) return n.time;
        return double.MaxValue;
    }

    // every step of the note's order before it has been hit or missed
    public static bool EarlierStepsJudged(Note note)
    {
        if (note.ticket == null) return true;
        foreach (Note n in note.ticket.notes)
        {
            if (n == note) return true;
            if (!n.judged) return false;
        }
        return true;
    }

    // a swipe note can be done right now: its window is open and the order's chopping is finished
    public bool CanSwipeNow(Note note) =>
        note != null && !note.judged && SongTime >= note.time - note.earlyWindow && SongTime <= note.time + note.lateWindow
        && (!swipeAnytime || EarlierStepsJudged(note));

    // a swipe the player can do right now (its window is open and its order's chopping is finished), or null;
    // the earliest one going `preferred` if there is one, else the earliest
    public Note DueSwipe(SwipeDirection preferred = SwipeDirection.None)
    {
        if (!IsPlaying) return null;
        Note first = null;
        for (int i = firstPending; i < Song.notes.Count; i++)
        {
            Note note = Song.notes[i];
            if (note.time - SongTime > maxEarlyWindow) break;
            if (!note.IsSwipe || !CanSwipeNow(note)) continue;
            if (preferred == SwipeDirection.None || note.direction == preferred) return note;
            first ??= note;
        }
        return first;
    }

    // latest song time a tap note can still be hit
    public double LatestHitTime(Note note) => note.time + note.lateWindow;

    // the tap note's hit window is open right now
    public bool InWindow(Note note) =>
        note != null && !note.judged && SongTime >= note.time - note.earlyWindow && SongTime <= note.time + note.lateWindow;

    // Adds an order to the song while it plays (the tutorial adds them as the player learns). It has to start
    // after the last order ends. Returns its ticket, or null if it couldn't be added.
    public Ticket AddOrder(Recipe recipe, double beat)
    {
        if (Song == null || recipe == null) return null;
        Ticket ticket = ChartLoader.BuildTicket(recipe, beat, Song.SecondsPerBeat, "AddOrder", null);
        if (ticket == null) return null;

        var tickets = Song.tickets;
        if (tickets.Count > 0 && ticket.startTime <= tickets[^1].endTime)
        {
            Debug.LogWarning($"Conductor: order '{recipe.name}' at beat {beat} would overlap the last order; not added", this);
            return null;
        }
        ticket.id = tickets.Count + 1;
        tickets.Add(ticket);
        Song.notes.AddRange(ticket.notes); // all later than every note already there, so still in time order
        SetHitWindows();                   // swipe windows depend on the orders around them
        return ticket;
    }

    // drops every order (the tutorial starts from an empty song and adds its own)
    public void ClearOrders()
    {
        if (Song == null) return;
        Song.tickets.Clear();
        Song.notes.Clear();
        firstPending = nextTicketToQueue = nextTicketToActivate = nextTicketToFinish = 0;
        SetHitWindows();
    }

    // the earliest unjudged tap note of this type whose hit window is open right now, or null
    public Note DueNote(ActionType type)
    {
        if (!IsPlaying) return null;
        for (int i = firstPending; i < Song.notes.Count; i++)
        {
            Note note = Song.notes[i];
            if (note.time - SongTime > maxEarlyWindow) break;
            if (note.type == type && !note.IsHold && InWindow(note)) return note;
        }
        return null;
    }

    void PlayActionSound(ActionType type)
    {
        foreach (ActionSound s in actionSounds)
        {
            if (s.type != type || s.clip == null) continue;
            sfxSource.PlayOneShot(s.clip, s.volume);
            return;
        }
    }

    // ---------- Hold notes ----------

    // Call every frame the player is performing a held action (e.g. while the ladle is stirring).
    // Not calling it is "let go" (after holdBreakGrace).
    // `beganSecondsAgo`: how long ago the action actually began, if recognizing it took time (a stir is only
    // recognized after some circling), so that time counts too and the start is judged from when it began.
    public void HoldAction(ActionType type, double beganSecondsAgo = 0)
    {
        int i = (int)type;
        double now = Now;
        bool continuing = IsHoldingAction(type);
        if (!continuing) holdBeganTime[i] = now - Math.Max(0.0, beganSecondsAgo);
        holdReportFrame[i] = Time.frameCount;
        holdReportTime[i] = now;
    }

    // true while the action is being performed: reported within the last frame or so
    // (time-based, so an uneven frame or a reporter that runs before this script doesn't drop it)
    public bool IsHoldingAction(ActionType type) =>
        holdReportFrame[(int)type] >= Time.frameCount - 1 || SongTime - holdReportTime[(int)type] <= HoldReportTimeout;

    const double HoldReportTimeout = 0.1;

    // performing it, or let go less than holdBreakGrace ago
    bool IsHoldAlive(ActionType type) => IsHoldingAction(type) || SongTime - holdReportTime[(int)type] <= holdBreakGrace;

    // 0..1 through the hold note's length (by song time), for visuals
    public float HoldProgress(Note note)
    {
        if (note == null || !note.IsHold) return 0f;
        return Mathf.Clamp01((float)((SongTime - note.time) / note.Duration));
    }

    // 0..1 how much of the hold note the player has performed so far (1 once it's completed)
    public float HoldCoverage(Note note)
    {
        if (note == null || !note.IsHold) return 0f;
        if (note.judged && note.result != Judgement.Miss) return 1f;
        return Mathf.Clamp01((float)(note.holdCovered / HoldSpan(note)));
    }

    double HoldEnd(Note note) => Math.Max(note.time + 0.01, note.endTime - holdEndLeeway);
    double HoldSpan(Note note) => HoldEnd(note) - note.time;

    // length of [a0, a1] that falls inside [b0, b1]
    static double Overlap(double a0, double a1, double b0, double b1) => Math.Max(0.0, Math.Min(a1, b1) - Math.Max(a0, b0));

    // Hold notes are judged on how much of them the player performs. The player can join one already in
    // progress (or start before it: that counts as on time), drop out briefly (holdBreakGrace) or for longer and
    // pick it back up. At its end it's a hit if at least holdMinCoverage of it was performed.
    void UpdateHolds()
    {
        double previous = lastHoldUpdate;
        lastHoldUpdate = SongTime;

        for (int i = firstPending; i < Song.notes.Count; i++)
        {
            Note note = Song.notes[i];
            if (note.time - holdStartWindow > SongTime) break; // this and all later notes haven't opened yet
            if (note.judged || !note.IsHold) continue;

            int type = (int)note.type;
            double end = HoldEnd(note);

            switch (note.holdState)
            {
                case HoldState.Waiting:
                    if (IsHoldingAction(note.type) && !IsAnotherHoldRunning(note))
                    {
                        // count from when the action really began (it may have been recognized a bit later),
                        // but not from before the note, or time already counted
                        double began = Math.Max(holdBeganTime[type], note.holdCoveredUntil);
                        note.holdCovered += Overlap(began, SongTime, note.time, end);
                        note.holdCoveredUntil = SongTime;
                        if (!note.holdJoined)
                        {
                            note.holdJoined = true;
                            note.delta = Math.Max(0.0, holdBeganTime[type] - note.time); // already doing it early = on the beat
                        }
                        note.holdState = HoldState.Holding;
                        PlayActionSound(note.type);
                        HoldStarted?.Invoke(note);
                    }
                    break;

                case HoldState.Holding:
                    if (IsHoldAlive(note.type))
                    {
                        note.holdCovered += Overlap(Math.Max(previous, note.holdCoveredUntil), SongTime, note.time, end);
                        note.holdCoveredUntil = SongTime;
                    }
                    else
                    {
                        note.holdState = HoldState.Waiting; // dropped out; can pick it back up
                    }
                    break;
            }

            if (SongTime >= end)
            {
                double coverage = note.holdCovered / HoldSpan(note);
                bool hit = coverage >= holdMinCoverage - 1e-6;
                // Perfect needs an on-time start and nearly all of it; a negative window can't be met
                double perfect = coverage >= holdPerfectCoverage ? holdPerfectWindow : -1.0;
                Judge(note, hit, note.delta, perfect);
            }
        }
    }

    // one stir can't count for two overlapping hold notes of the same action
    bool IsAnotherHoldRunning(Note note)
    {
        for (int i = firstPending; i < Song.notes.Count; i++)
        {
            Note other = Song.notes[i];
            if (other.time > note.time) break;
            if (other != note && other.type == note.type && !other.judged && other.holdState == HoldState.Holding)
                return true;
        }
        return false;
    }

    // marks tap notes whose window has passed without a hit as missed (holds are handled by UpdateHolds)
    void ExpireMissedNotes()
    {
        for (int i = firstPending; i < Song.notes.Count; i++)
        {
            Note note = Song.notes[i];
            if (note.judged || note.IsHold) continue;
            double late = SongTime - note.time;
            if (late <= note.lateWindow)
            {
                if (late <= tolerance) break; // still hittable, and so is everything after it (no window is narrower)
                continue; // still hittable; a later note with a narrower window may already have expired
            }
            Judge(note, false, 0.0, PerfectWindow(note));
        }

        while (firstPending < Song.notes.Count && Song.notes[firstPending].judged)
            firstPending++;
    }

    // records a hit/miss on the note and its ticket, and fires the matching events
    void Judge(Note note, bool hit, double delta, double perfect)
    {
        note.judged = true;
        note.delta = delta;
        if (note.IsHold) note.holdState = HoldState.Done;
        note.result = !hit ? Judgement.Miss
                    : Math.Abs(delta) <= perfect ? Judgement.Perfect
                    : Judgement.Good;

        Ticket t = note.ticket;
        t.judgedCount++;

        if (hit)
        {
            t.hits++;
            NoteHit?.Invoke(note, delta);
        }
        else
        {
            t.misses++;
            NoteMissed?.Invoke(note);
        }
    }

    // a ticket is Done once all its notes are judged AND finishLeewayBeats have passed since its
    // last note, so finishing it (and whatever spawns off TicketFinished) doesn't land on top of
    // the player's final action
    void FinishTickets()
    {
        double leeway = finishLeewayBeats * Song.SecondsPerBeat;
        var tickets = Song.tickets;

        while (nextTicketToFinish < tickets.Count)
        {
            Ticket t = tickets[nextTicketToFinish];
            if (!t.IsFinished || SongTime < t.endTime + leeway) return;

            nextTicketToFinish++;
            t.state = TicketState.Done;
            TicketFinished?.Invoke(t);
        }
    }

    // advances tickets to Queued / Active once the song reaches their lead times
    void UpdateTickets()
    {
        double spb = Song.SecondsPerBeat;
        var tickets = Song.tickets;

        while (nextTicketToQueue < tickets.Count &&
               SongTime >= tickets[nextTicketToQueue].startTime - queueLeadBeats * spb)
        {
            Ticket t = tickets[nextTicketToQueue++];
            t.state = TicketState.Queued;
            TicketQueued?.Invoke(t);
        }

        // only queued tickets can activate, so a ticket is always Queued before it's Active
        while (nextTicketToActivate < nextTicketToQueue &&
               SongTime >= tickets[nextTicketToActivate].startTime - activeLeadBeats * spb)
        {
            Ticket t = tickets[nextTicketToActivate++];
            t.state = TicketState.Active;
            TicketActivated?.Invoke(t);
        }
    }

    void OnValidate()
    {
        tolerance = Math.Max(0.0, tolerance);
        perfectWindow = Math.Clamp(perfectWindow, 0.0, tolerance);
        swipeEarlyBeats = Math.Max(0.0, swipeEarlyBeats);
        swipeLateBeats = Math.Max(0.0, swipeLateBeats);
        swipeClearance = Math.Max(0.0, swipeClearance);
        swipePerfectWindow = Math.Max(0.0, swipePerfectWindow);
        finisherTolerance = Math.Max(0.0, finisherTolerance);
        finisherPerfectWindow = Math.Clamp(finisherPerfectWindow, 0.0, Math.Max(finisherTolerance, tolerance));
        holdStartWindow = Math.Max(0.0, holdStartWindow);
        holdPerfectCoverage = Mathf.Max(holdPerfectCoverage, holdMinCoverage);
        holdPerfectWindow = Math.Clamp(holdPerfectWindow, 0.0, holdStartWindow);
        holdBreakGrace = Math.Max(0.0, holdBreakGrace);
        holdEndLeeway = Math.Max(0.0, holdEndLeeway);
        leadIn = Math.Max(0.0, leadIn);
        startBeat = Math.Max(0.0, startBeat);
        activeLeadBeats = Math.Max(0.0, activeLeadBeats);
        finishLeewayBeats = Math.Max(0.0, finishLeewayBeats);
        queueLeadBeats = Math.Max(activeLeadBeats, queueLeadBeats); // must queue before activating
    }
}
