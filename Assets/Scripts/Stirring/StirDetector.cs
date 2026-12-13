using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

// Watches the spoon tip and decides whether the player is stirring right now.
//
// Stirring = the tip's path keeps turning the same way (around the pot axis), measured as the sum of the
// turning angles between consecutive movement steps over the last `stirWindow` seconds. Any loop adds up to
// 360 degrees per lap whatever its size, center or shape, so small circles, ovals and wobbly loops all count.
// Back-and-forth doesn't: a straight stroke doesn't turn, the turnaround is a ~180 degree reversal (which
// wipes the tally), and arcs swept back and forth cancel out. Holding still doesn't either: the tip has to
// keep moving at a real speed, and hand-tracking jitter (small random turns) fails the consistency check.
//
// While stirring it reports the stir to the Conductor every frame (stir notes are hold notes) and keeps the
// controller humming: a light continuous rumble that grows with stirring speed and, during a stir note,
// with how far through the note the player is. Notes starting / completing / failing get their own pulses.
public class StirDetector : MonoBehaviour
{
    [Header("References")]
    [Tooltip("The inside of the pot. If empty, the legacy Stir Zone cylinder is used instead.")]
    [SerializeField] PotVolume pot;
    [Tooltip("Legacy: position = center, up = pot axis, X/Z scale = diameter, Y scale = half height. Only used without a Pot.")]
    [SerializeField] Transform stirZone;
    [SerializeField] Transform stirPoint;
    [SerializeField] Conductor conductor;

    [Header("Stir detection")]
    [Tooltip("Tip must move this far (meters, across the pot) between samples. Smaller = smaller circles count.")]
    [SerializeField, Min(0.002f)] float minStepDistance = 0.007f;
    [Tooltip("Tip speed (m/s) below which the motion doesn't count. Keeps a still or drifting hand from stirring.")]
    [SerializeField, Min(0f)] float minimumTipSpeed = 0.08f;
    [Tooltip("Stirring stops this many seconds after the tip stops moving at stirring speed.")]
    [SerializeField, Min(0.05f)] float stopWhenStillAfter = 0.25f;
    [Tooltip("How consistently the turns must go one way (0-1) to start stirring. Jitter turns both ways and fails this.")]
    [SerializeField, Range(0f, 1f)] float minConsistency = 0.7f;
    [Tooltip("Stirring is judged on the circling done over this many recent seconds.")]
    [SerializeField, Min(0.1f)] float stirWindow = 0.7f;
    [Tooltip("Degrees of circling within the window needed to START stirring (360 = one full lap).")]
    [SerializeField, Min(1f)] float startDegrees = 75f;
    [Tooltip("Degrees of circling within the window needed to KEEP stirring (lower than start, so it doesn't flicker).")]
    [SerializeField, Min(1f)] float keepDegrees = 40f;
    [Tooltip("A stir also starts as soon as the most recent stretch of circling alone is enough and consistent enough, made of at least this many turns, even if the window still holds the wobble of pushing the spoon into the pot from before it. (The whole window is checked too.)")]
    [SerializeField, Min(2)] int minStartTurns = 3;
    [Tooltip("A turn sharper than this between two steps is a reversal (back-and-forth). Before stirring is recognized it wipes the circling so far; once stirring, a single one is ignored (tracking jitter or a snag on the wall), and real back-and-forth stops the stir by not circling.")]
    [SerializeField, Range(90f, 180f)] float reversalAngle = 155f;
    [Tooltip("A stir in progress only stops after it has fallen short of the keep amount for this long (seconds), so a slow or lopsided lap doesn't cut the stir out for a moment.")]
    [SerializeField, Min(0f)] float keepGrace = 0.25f;
    [Tooltip("Circling speed (degrees per second) that counts as full-strength stirring for sound, haptics and visuals.")]
    [SerializeField, Min(30f)] float fullSpeed = 400f;
    [Tooltip("The live stir speed (StirRate) is measured over this many recent seconds. Shorter = more immediate, jumpier.")]
    [SerializeField, Min(0.05f)] float rateWindow = 0.3f;
    [Tooltip("How long the tip may leave the pot before stirring stops.")]
    [SerializeField, Min(0f)] float exitGraceTime = 0.2f;
    [Tooltip("After stirring stops, picking it back up within this many seconds only needs the (lower) keep amount of circling, so a brief stumble doesn't cost a full restart.")]
    [SerializeField, Min(0f)] float resumeWindow = 0.8f;
    [Tooltip("Longest frame (seconds) the detector counts. A hitch longer than this (e.g. while things spawn) isn't mistaken for the spoon stopping.")]
    [SerializeField, Min(0.01f)] float maxFrameTime = 0.05f;
    [Tooltip("For this many seconds after an ingredient lands in the pot (or a frame hitch), a stir in progress can't drop out and starting one only needs the keep amount of circling. Landings come with a burst of work (sounds, splashes, the next order's ingredients) and a hand that pauses to watch them; neither should cost the player their stir.")]
    [SerializeField, Min(0f)] float disturbanceGrace = 0.5f;

    [Header("Haptics")]
    [SerializeField] bool haptics = true;
    [Tooltip("Continuous rumble while stirring, scaled by stirring speed: Min when barely stirring, Max at full speed.")]
    [SerializeField, Range(0f, 1f)] float stirRumbleMin = 0.01f;
    [SerializeField, Range(0f, 1f)] float stirRumbleMax = 0.15f;
    [Tooltip("Extra rumble during a stir note (ramping up from its start to its end), also scaled by stirring speed.")]
    [SerializeField, Range(0f, 1f)] float holdRumbleStart = 0.05f;
    [SerializeField, Range(0f, 1f)] float holdRumbleEnd = 0.25f;
    [SerializeField, Min(0.02f)] float rumbleInterval = 0.06f;
    [Tooltip("Accent pulse every lap.")]
    [SerializeField, Range(0f, 1f)] float lapAmplitude = 0.15f;
    [SerializeField, Min(0f)] float lapDuration = 0.04f;
    [SerializeField, Range(0f, 1f)] float holdStartAmplitude = 0.45f;
    [SerializeField, Min(0f)] float holdStartDuration = 0.08f;
    [SerializeField, Range(0f, 1f)] float holdCompleteAmplitude = 0.9f;
    [SerializeField, Min(0f)] float holdCompleteDuration = 0.25f;
    [SerializeField, Range(0f, 1f)] float holdMissAmplitude = 0.2f;
    [SerializeField, Min(0f)] float holdMissDuration = 0.35f;

    [Header("Events")]
    [SerializeField] UnityEvent onStirStarted;
    [SerializeField] UnityEvent onStirStopped;

    [SerializeField] bool showDebugLogs;

    struct Turn { public float time, start, degrees; } // start: when the motion it belongs to began

    XRGrabInteractable grab;
    readonly Queue<Turn> turns = new();
    float windowDegrees;    // signed sum of the turns in the queue
    float windowAbsDegrees; // sum of their sizes, for the consistency check
    Vector3 prevPoint, prevStep;
    float prevTime, lastInsideTime, lastMoveTime, lapAccum, nextRumbleTime, liveRate;
    float prevStepStart; // when the previous step began
    float clock;         // the detector's own time: like Time.time, but a frame hitch only counts as maxFrameTime
    float lastStirringTime = -10f;
    float circlingSince; // when the circling now in the window began (the stir is reported as starting then)
    float disturbedUntil = -10f; // see disturbanceGrace
    float lastKeepTime = -10f;   // last time the circling met the keep amount (see keepGrace)
    float nextWhyLog;            // diagnostics: when to next explain why a stir isn't starting
    bool hasPrevPoint, hasPrevStep;

    public bool IsStirring { get; private set; }
    public bool IsInPot { get; private set; }
    public bool IsGrabbed => grab != null && grab.isSelected;
    public Transform Tip => stirPoint;

    // signed circling speed right now, degrees per second (+ = clockwise seen from above, like Transform.Rotate).
    // Measured over the last rateWindow seconds; 0 when not stirring.
    public float StirRate => liveRate;
    // 0..1 how fast the player is stirring (0 when not stirring)
    public float Energy => IsStirring ? Mathf.Clamp01(Mathf.Abs(liveRate) / fullSpeed) : 0f;
    // the stir note being held right now, if any
    public Note HeldNote { get; private set; }

    Vector3 Axis => pot != null ? pot.Up : stirZone.up;

    void Awake()
    {
        grab = GetComponentInParent<XRGrabInteractable>();
        if (stirPoint == null) stirPoint = transform;
        if (grab == null) Debug.LogError("StirDetector: no XRGrabInteractable on this object or its parents.", this);
    }

    void OnEnable()
    {
        if (grab != null) grab.selectExited.AddListener(OnReleased);
        IngredientTarget.AnyLanded += OnAnyLanded;
        if (conductor != null)
        {
            conductor.HoldStarted += OnHoldStarted;
            conductor.NoteHit += OnNoteHit;
            conductor.NoteMissed += OnNoteMissed;
            conductor.SongStarted += OnSongStarted;
        }
    }

    void OnDisable()
    {
        if (grab != null) grab.selectExited.RemoveListener(OnReleased);
        IngredientTarget.AnyLanded -= OnAnyLanded;
        if (conductor != null)
        {
            conductor.HoldStarted -= OnHoldStarted;
            conductor.NoteHit -= OnNoteHit;
            conductor.NoteMissed -= OnNoteMissed;
            conductor.SongStarted -= OnSongStarted;
        }
        ResetMotion();
    }

    void OnReleased(SelectExitEventArgs args) => ResetMotion();
    void OnSongStarted() => HeldNote = null;

    // something landed in the soup: hold the stir steady through the moment
    void OnAnyLanded(IngredientTarget target, bool liquid)
    {
        if (target is not PotContents) return;
        Disturbed("an ingredient landed in the pot");
    }

    void Disturbed(string why)
    {
        bool fresh = clock >= disturbedUntil;
        disturbedUntil = clock + disturbanceGrace;
        if (showDebugLogs && fresh && (IsStirring || IsInPot)) Debug.Log($"[Stir] {Stamp} {why}: holding the stir steady for {disturbanceGrace:F2}s", this);
    }

    void Update()
    {
        clock += Mathf.Min(Time.deltaTime, maxFrameTime);
        if (Time.unscaledDeltaTime > maxFrameTime && IsGrabbed)
        {
            // a hitch: the tip jumped a whole hitch's worth in one step. Don't read a turn (or a fake reversal,
            // which would wipe the circling so far) across it; start the path fresh from here.
            hasPrevPoint = hasPrevStep = false;
            Disturbed($"long frame ({Time.unscaledDeltaTime * 1000f:F0}ms)");
        }
        if ((pot == null && stirZone == null) || stirPoint == null || !IsGrabbed)
        {
            ResetMotion();
            return;
        }

        IsInPot = IsTipInPot();
        if (IsInPot)
        {
            lastInsideTime = clock;
            Sample();
        }
        else
        {
            // drop the sample history so re-entry doesn't create a huge fake step
            hasPrevPoint = hasPrevStep = false;
        }

        PruneWindow();

        // stopped moving: whatever circling is in the window is stale
        bool moving = clock - lastMoveTime <= stopWhenStillAfter;
        if (!moving) ClearWindow();

        bool insideOrGrace = IsInPot || clock - lastInsideTime <= exitGraceTime;
        float circling = Mathf.Abs(windowDegrees);
        float consistency = windowAbsDegrees > 0f ? circling / windowAbsDegrees : 0f;
        bool disturbed = clock < disturbedUntil;
        // just stopped, or something just landed: picking back up is easier
        bool resuming = clock - lastStirringTime <= resumeWindow || disturbed;
        float need = resuming ? keepDegrees : startDegrees;
        bool starts = circling >= need && consistency >= minConsistency;
        float recentStart = circlingSince;
        // the window may still hold the wobble of the spoon going in; the clean circling since then counts on its own
        if (!starts && !IsStirring) starts = RecentCircling(need, out recentStart);
        if (circling >= keepDegrees) lastKeepTime = clock;
        // a lap that comes up a little short (slow, lopsided) doesn't drop the stir straight away
        bool keeps = clock - lastKeepTime <= keepGrace;
        bool stir = insideOrGrace && ((moving && (IsStirring ? keeps : starts)) || (IsStirring && disturbed));
        if (showDebugLogs && !stir && IsInPot && moving && clock >= nextWhyLog && circling > 0f)
        {
            nextWhyLog = clock + 0.3f;
            Debug.Log($"[Stir] {Stamp} not stirring yet: {circling:F0} of {(resuming ? keepDegrees : startDegrees):F0} degrees of circling, {consistency:P0} one way (needs {minConsistency:P0})" + (disturbed ? ", just after a landing" : ""), this);
        }
        if (showDebugLogs && IsStirring && !stir)
            Debug.Log($"[Stir] {Stamp} stopped: " + (!insideOrGrace ? "the tip left the pot"
                : !moving ? $"the tip stopped moving (slower than {minimumTipSpeed:F2} m/s for {stopWhenStillAfter:F2}s)"
                : $"only {circling:F0} degrees of circling in the last {stirWindow:F1}s (needs {keepDegrees:F0})"), this);
        if (showDebugLogs && IsStirring && Time.unscaledDeltaTime > maxFrameTime)
            Debug.Log($"[Stir] {Stamp} long frame while stirring", this);
        if (stir && !IsStirring) circlingSince = Mathf.Max(circlingSince, recentStart); // when the counted circling began
        SetStirring(stir);

        float rate = IsStirring ? RecentDegrees(rateWindow) / rateWindow : 0f;
        // held through a disturbance: keep the soup swirling and the stir humming at the speed it had
        liveRate = IsStirring && disturbed && Mathf.Abs(rate) < Mathf.Abs(liveRate) ? liveRate : rate;

        if (IsStirring)
        {
            lastStirringTime = clock;
            // recognizing a stir takes some circling; tell the conductor when it really began
            if (conductor != null) conductor.HoldAction(ActionType.Stir, Mathf.Clamp(clock - circlingSince, 0f, stirWindow));
            Rumble();
        }
    }

    // turns the tip's path into signed turning angles around the pot axis
    void Sample()
    {
        Vector3 pos = stirPoint.position;
        if (!hasPrevPoint)
        {
            prevPoint = pos;
            prevTime = clock;
            hasPrevPoint = true;
            return;
        }

        Vector3 step = Vector3.ProjectOnPlane(pos - prevPoint, Axis); // ignore up/down bobbing
        float stepLength = step.magnitude;
        if (stepLength < minStepDistance) return;

        float dt = Mathf.Max(clock - prevTime, 0.0001f);
        float tipSpeed = stepLength / dt;
        float stepStart = prevTime;
        prevPoint = pos;
        prevTime = clock;

        if (tipSpeed < minimumTipSpeed)
        {
            hasPrevStep = false; // paused: the next step starts a fresh stroke
            return;
        }
        lastMoveTime = clock;

        if (!hasPrevStep)
        {
            prevStep = step;
            prevStepStart = stepStart;
            hasPrevStep = true;
            return;
        }

        float turn = Vector3.SignedAngle(prevStep, step, Axis);
        float turnStart = prevStepStart; // the motion this turn belongs to began with the previous step
        prevStep = step;
        prevStepStart = stepStart;

        if (Mathf.Abs(turn) >= reversalAngle)
        {
            // one odd step mid-stir (or just after one, or as pieces land): ignore it rather than losing the stir
            if (IsStirring || clock - lastStirringTime <= resumeWindow || clock < disturbedUntil) return;
            // back-and-forth: whatever circling came before doesn't count
            ClearWindow();
            if (showDebugLogs) Debug.Log("StirDetector: reversal, circling reset.", this);
            return;
        }
        if (Mathf.Abs(turn) < 0.5f) return; // straight

        if (turns.Count == 0) circlingSince = turnStart;
        turns.Enqueue(new Turn { time = clock, start = turnStart, degrees = turn });
        windowDegrees += turn;
        windowAbsDegrees += Mathf.Abs(turn);

        if (IsStirring) CountLaps(Mathf.Abs(turn));
    }

    void PruneWindow()
    {
        float cutoff = clock - stirWindow;
        while (turns.Count > 0 && turns.Peek().time < cutoff)
        {
            float d = turns.Dequeue().degrees;
            windowDegrees -= d;
            windowAbsDegrees -= Mathf.Abs(d);
        }
        if (turns.Count == 0) windowDegrees = windowAbsDegrees = 0f; // clear float drift
    }

    readonly List<Turn> scratchTurns = new();

    // the newest turns alone: at least minStartTurns of them circling `need` degrees one way, consistently
    // enough? `since` = when that circling began
    bool RecentCircling(float need, out float since)
    {
        since = clock;
        if (turns.Count < minStartTurns) return false;
        scratchTurns.Clear();
        scratchTurns.AddRange(turns);
        float sum = 0f, abs = 0f;
        for (int i = scratchTurns.Count - 1; i >= 0; i--)
        {
            sum += scratchTurns[i].degrees;
            abs += Mathf.Abs(scratchTurns[i].degrees);
            if (scratchTurns.Count - i < minStartTurns) continue;
            if (Mathf.Abs(sum) >= need && Mathf.Abs(sum) >= minConsistency * abs)
            {
                since = scratchTurns[i].start;
                return true;
            }
        }
        return false;
    }

    // signed sum of the turns made in the last `seconds`
    float RecentDegrees(float seconds)
    {
        float cutoff = clock - seconds, sum = 0f;
        foreach (Turn t in turns)
            if (t.time >= cutoff) sum += t.degrees;
        return sum;
    }

    void ClearWindow()
    {
        turns.Clear();
        windowDegrees = windowAbsDegrees = 0f;
    }

    string Stamp => conductor != null ? $"song {conductor.SongTime:F2}s, frame {Time.unscaledDeltaTime * 1000f:F0}ms," : "";

    void SetStirring(bool stirring)
    {
        if (stirring == IsStirring) return;
        IsStirring = stirring;
        lapAccum = 0f;

        if (showDebugLogs && stirring) Debug.Log($"[Stir] {Stamp} started", this);
        if (stirring) onStirStarted?.Invoke();
        else onStirStopped?.Invoke();
    }

    bool IsTipInPot()
    {
        Vector3 tip = stirPoint.position;
        if (pot != null) return pot.Contains(tip);

        // legacy cylinder from the stir zone's scale (a Cylinder primitive is 2 units tall)
        Vector3 offset = tip - stirZone.position;
        float radius = 0.5f * Mathf.Min(Mathf.Abs(stirZone.lossyScale.x), Mathf.Abs(stirZone.lossyScale.z));
        float halfHeight = Mathf.Abs(stirZone.lossyScale.y);
        return Vector3.ProjectOnPlane(offset, stirZone.up).magnitude <= radius
            && Mathf.Abs(Vector3.Dot(offset, stirZone.up)) <= halfHeight;
    }

    void ResetMotion()
    {
        ClearWindow();
        hasPrevPoint = hasPrevStep = false;
        IsInPot = false;
        liveRate = 0f;
        SetStirring(false);
    }

    // ---------- Haptics ----------

    bool IsHoldingNote => HeldNote != null && HeldNote.holdState == HoldState.Holding;

    void Rumble()
    {
        if (clock < nextRumbleTime) return;
        nextRumbleTime = clock + rumbleInterval;

        // everything scales with stirring speed: slow stirring is barely felt, fast stirring hums
        float energy = Energy;
        float amplitude = Mathf.Lerp(stirRumbleMin, stirRumbleMax, energy);
        if (IsHoldingNote)
            amplitude += energy * Mathf.Lerp(holdRumbleStart, holdRumbleEnd, conductor.HoldProgress(HeldNote));

        if (amplitude >= 0.01f)
            Pulse(amplitude, rumbleInterval * 1.5f); // overlap slightly so it feels continuous
    }

    void CountLaps(float degrees)
    {
        lapAccum += degrees;
        if (lapAccum < 360f) return;
        lapAccum -= 360f;
        Pulse(lapAmplitude, lapDuration);
    }

    void OnHoldStarted(Note note)
    {
        if (note.type != ActionType.Stir) return;
        HeldNote = note;
        Pulse(holdStartAmplitude, holdStartDuration);
    }

    void OnNoteHit(Note note, double delta)
    {
        if (note.type != ActionType.Stir) return;
        if (note == HeldNote) HeldNote = null;
        Pulse(holdCompleteAmplitude, holdCompleteDuration);
    }

    void OnNoteMissed(Note note)
    {
        if (note.type != ActionType.Stir) return;
        if (note == HeldNote) HeldNote = null;
        Pulse(holdMissAmplitude, holdMissDuration);
    }

    void Pulse(float amplitude, float duration)
    {
        if (haptics && IsGrabbed) GrabHaptics.Send(grab, amplitude, duration);
    }

    void OnValidate() => keepDegrees = Mathf.Min(keepDegrees, startDegrees);

    void OnDrawGizmosSelected()
    {
        if (stirPoint == null) return;
        Gizmos.color = IsStirring ? Color.green : IsInPot ? Color.yellow : Color.red;
        Gizmos.DrawWireSphere(stirPoint.position, 0.015f);
    }
}
