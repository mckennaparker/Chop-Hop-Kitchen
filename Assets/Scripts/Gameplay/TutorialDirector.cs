using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

// The tutorial: teaches the moves one short lesson at a time. It runs when the Tutorial chart is picked in the
// song menu. It is meant to be learned by watching, not reading:
//
//   Grab      An arrow bobs over each tool the lesson needs (knife / spoon) until the player is holding it.
//             Nothing else happens until then, so a player who hasn't picked anything up never falls behind.
//   Watch     A see-through "ghost" of each tool does the lesson's whole recipe once, on the click, at the
//             real stations, with a one-word cue ("CHOP", "SWIPE LEFT", "FLICK UP"...) over each station.
//   Practice  Real orders, one after another. The ghost and the cues keep showing each move just ahead of
//             time, so the player can copy them. Orders keep coming until every move the lesson teaches has
//             been HIT 3 times. Missing never ends anything: after a couple of misses in a row the ghost shows
//             the recipe again, and putting a tool down goes back to Grab.
//
// The song never ends on its own while the tutorial runs (Conductor.HoldOpen): only once every lesson is
// learned (or the player quits from the menu).
//
// The chart (Songs/Tutorial/Tutorial.json) has no orders of its own; it lists the practice recipes and the
// lessons (title, one short line, the recipe, and the moves it counts). The panel above the ticket rail shows
// only the lesson name, that line, what to do right now and the progress dots. A click marks every beat
// (there's no music in the tutorial).
public class TutorialDirector : MonoBehaviour
{
    [SerializeField] Conductor conductor;
    [Tooltip("The tutorial chart (recipes + lessons). The tutorial runs whenever this chart is played.")]
    [SerializeField] TextAsset tutorialChart;
    [Tooltip("Colors for the station cues (optional).")]
    [SerializeField] ActionStyles styles;

    [Header("Scene")]
    [SerializeField] XRBaseInteractable knife;
    [Tooltip("The knife's Blade (its edge); found on the knife if empty.")]
    [SerializeField] Blade blade;
    [Tooltip("The knife's handle: +Z along the blade, +Y out of the spine.")]
    [SerializeField] Transform knifeHandle;
    [SerializeField] XRBaseInteractable spoon;
    [Tooltip("The bowl end of the spoon; taken from the SpoonGrabInteractable if empty.")]
    [SerializeField] Transform spoonTip;
    [SerializeField] Transform board;
    [SerializeField] Transform pot;
    [Tooltip("Height of the soup above the pot's origin (meters).")]
    [SerializeField] float potSurface = 0.1f;
    [SerializeField] Transform plate;
    [Tooltip("Height the plate floats at after a flip, above the plate's origin (PlateToss's toss height).")]
    [SerializeField] float plateFloat = 0.36f;

    [Header("Look")]
    [Tooltip("See-through material for the ghost tools (URP Unlit, transparent).")]
    [SerializeField] Material ghostMaterial;
    [Tooltip("Material for the arrows over the tools (URP Unlit).")]
    [SerializeField] Material arrowMaterial;
    [SerializeField] Color ghostColor = new(0.55f, 0.9f, 1f, 1f);
    [SerializeField, Range(0f, 1f)] float ghostAlphaWatch = 0.65f;
    [SerializeField, Range(0f, 1f)] float ghostAlphaPractice = 0.4f;
    [Tooltip("Text height of the station cues (TextMeshPro world font size).")]
    [SerializeField, Min(0.05f)] float cueFontSize = 0.45f;

    [Header("Pacing (beats)")]
    [Tooltip("Beats from a lesson starting (or the tools being picked up) to the ghost's demo.")]
    [SerializeField, Min(0f)] float watchLeadBeats = 3f;
    [Tooltip("Gap after the previous order before the next one.")]
    [SerializeField, Min(0f)] float gapBeats = 2f;
    [Tooltip("A practice order is always added at least this far ahead, so it shows up on the rail in time.")]
    [SerializeField, Min(0f)] float minLeadBeats = 4f;
    [Tooltip("Misses in a row (of the moves being learned) before the ghost shows the recipe again.")]
    [SerializeField, Min(1)] int missesBeforeReplay = 2;
    [Tooltip("Beats ahead of a step that its ghost move and cue start showing.")]
    [SerializeField, Min(0.5f)] float cueLeadBeats = 1.5f;
    [Tooltip("Wait for the player to hold the tools before each lesson (skipped without a headset).")]
    [SerializeField] bool requireGrab = true;

    [Header("Panel")]
    [SerializeField] Vector3 panelPosition = new(0f, 1.72f, 1.37f);
    [Tooltip("Text height (TextMeshPro world font size; 1 = about 10 cm).")]
    [SerializeField, Min(0.05f)] float fontSize = 0.42f;
    [SerializeField] Vector2 panelSize = new(1.2f, 0.55f);
    [SerializeField] Color titleColor = new(1f, 0.82f, 0.29f);
    [SerializeField] Color doneColor = new(0.49f, 0.98f, 0.49f);
    [SerializeField] Color missColor = new(1f, 0.45f, 0.4f);
    [Tooltip("Seconds the 'learned!' line stays up after a lesson is done.")]
    [SerializeField, Min(0f)] float learnedTime = 2.5f;
    [Tooltip("Seconds 'Tutorial complete!' shows before the song ends.")]
    [SerializeField, Min(0f)] float completeTime = 4f;

    [Header("Metronome")]
    [SerializeField, Range(0f, 1f)] float clickVolume = 0.35f;

    // ---------- Data ----------

    [Serializable]
    class TargetData
    {
        public string action = "";
        public string direction = "";
        public int reps = 3;
    }

    [Serializable]
    class LessonData
    {
        public string title = "";
        public string text = "";
        public string recipe = "";
        public List<TargetData> targets = new();
    }

    [Serializable]
    class TutorialFile
    {
        public List<Recipe> recipes = new();
        public List<LessonData> lessons = new();
    }

    class Target
    {
        public ActionType type;
        public SwipeDirection direction;
        public int reps, hits;
    }

    class Lesson
    {
        public LessonData data;
        public Recipe recipe;
        public readonly List<Target> targets = new();
        public bool needsKnife, needsSpoon;
    }

    enum Phase { Grab, Watch, Practice, Done }

    enum Tool { Knife, Spoon }

    class Ghost
    {
        public Transform root;
        public Vector3 tipLocal; // the working point (knife edge middle / spoon bowl) in the ghost's frame
        public MaterialPropertyBlock block;
        public Renderer[] renderers;
        public float alpha = -1f;
    }

    class Cue
    {
        public TextMeshPro text;
        public Vector3 anchor;
    }

    readonly List<Lesson> lessons = new();
    readonly List<Ticket> lessonTickets = new(); // orders added for the current lesson
    bool active;
    Phase phase;
    int current, missStreak;
    bool replaying;      // the current Watch is a replay after misses
    Ticket demo;         // the ghost's demo order (not in the song: nothing is judged)
    string flashLine;
    Color flashColor;
    float flashUntil, completeAt;
    long lastClickBeat = long.MinValue;

    TextMeshPro panel;
    AudioSource clickSource;
    AudioClip click, accent;
    Ghost knifeGhost, spoonGhost;
    Transform knifeArrow, spoonArrow;
    Cue boardCue, potCue, plateCue;
    bool sceneBuilt;

    public bool IsRunning => active && phase != Phase.Done;

    void Awake()
    {
        panel = MakeText("Tutorial panel", transform, fontSize, panelSize);
        panel.alignment = TextAlignmentOptions.Top;
        clickSource = FeedbackUtil.CreateSource(transform, "Tutorial clicks", false, 0f);
        click = MakeClick("Click", 1500f);
        accent = MakeClick("Accent click", 2100f);
    }

    void OnEnable()
    {
        if (conductor == null) return;
        conductor.SongStarted += OnSongStarted;
        conductor.SongEnded += OnSongEnded;
        conductor.NoteHit += OnNoteHit;
        conductor.NoteMissed += OnNoteMissed;
    }

    void OnDisable()
    {
        if (conductor == null) return;
        conductor.SongStarted -= OnSongStarted;
        conductor.SongEnded -= OnSongEnded;
        conductor.NoteHit -= OnNoteHit;
        conductor.NoteMissed -= OnNoteMissed;
        if (active) conductor.HoldOpen = false;
        active = false;
        HideAll();
    }

    // ---------- Running ----------

    void OnSongStarted()
    {
        active = tutorialChart != null && conductor.ChartFile == tutorialChart && LoadLessons();
        conductor.HoldOpen = active;
        lastClickBeat = long.MinValue;
        flashUntil = 0f;
        if (!active)
        {
            HideAll();
            return;
        }
        BuildScene();
        conductor.ClearOrders(); // a restart keeps the orders added last time; start clean
        StartLesson(0);
    }

    void OnSongEnded()
    {
        if (active) conductor.HoldOpen = false;
        active = false;
        HideAll();
    }

    void OnNoteHit(Note note, double delta)
    {
        if (!IsRunning || !lessonTickets.Contains(note.ticket)) return;
        Lesson lesson = lessons[current];
        Target target = TargetFor(lesson, note);
        if (target == null) return;
        target.hits++;
        missStreak = 0;
        Flash(lesson.targets.Count > 1 && target.hits == target.reps ? $"{Label(note)}: got it!" : "Nice!", doneColor);
    }

    void OnNoteMissed(Note note)
    {
        if (!IsRunning || !lessonTickets.Contains(note.ticket)) return;
        if (TargetFor(lessons[current], note) == null) return;
        missStreak++;
        Flash("Missed! Copy the ghost", missColor);
    }

    void Update()
    {
        if (!active || conductor == null || !conductor.IsPlaying) return;
        Metronome();

        if (phase == Phase.Done)
        {
            if (Time.time >= completeAt + completeTime) conductor.HoldOpen = false; // ends once the last order is done
        }
        else
        {
            Lesson lesson = lessons[current];
            if (Learned(lesson))
            {
                Flash($"{lesson.data.title} learned!", doneColor, learnedTime);
                if (current + 1 < lessons.Count) StartLesson(current + 1);
                else { phase = Phase.Done; completeAt = Time.time; }
            }
            else
            {
                Advance(lesson);
            }
        }

        UpdateGuides();
        ShowPanel();
    }

    void StartLesson(int index)
    {
        current = index;
        missStreak = 0;
        replaying = false;
        lessonTickets.Clear();
        chopAims.Clear();
        demo = null;
        foreach (Target t in lessons[index].targets) t.hits = 0;
        phase = Phase.Grab;
    }

    void Advance(Lesson lesson)
    {
        double spb = conductor.Song.SecondsPerBeat;
        double now = conductor.SongTime;

        switch (phase)
        {
            case Phase.Grab:
                if (MissingTools(lesson) == "") StartWatch(lesson);
                break;

            case Phase.Watch:
                if (demo == null || now > demo.endTime + 0.5 * spb)
                {
                    demo = null;
                    phase = Phase.Practice;
                    missStreak = 0;
                }
                break;

            case Phase.Practice:
                // the next order is decided once this one's practiced moves are judged (hit or missed)
                if (HasPendingTargets(lesson)) break;
                if (missStreak >= missesBeforeReplay)
                {
                    // struggling: let the order finish, then the ghost shows the recipe again
                    if (!HasUnfinished()) { replaying = true; StartWatch(lesson); }
                }
                else if (MissingTools(lesson) != "")
                {
                    if (!HasUnfinished()) phase = Phase.Grab; // put a tool down: point at it again
                }
                else if (Needed(lesson))
                {
                    AddPracticeOrder(lesson);
                }
                break;
        }
    }

    void StartWatch(Lesson lesson)
    {
        double beat = NextBeat(watchLeadBeats);
        demo = ChartLoader.BuildTicket(lesson.recipe, beat, conductor.Song.SecondsPerBeat, "Tutorial demo", null);
        phase = Phase.Watch;
        missStreak = 0;
    }

    // the first even beat at least `lead` beats from now, and after the last order and the demo (with a gap)
    double NextBeat(double lead)
    {
        Song song = conductor.Song;
        double spb = song.SecondsPerBeat;
        double beat = conductor.SongTime / spb + lead;
        if (song.tickets.Count > 0) beat = Math.Max(beat, song.tickets[^1].endTime / spb + gapBeats);
        if (demo != null) beat = Math.Max(beat, demo.endTime / spb + gapBeats);
        return Math.Ceiling(beat / 2.0) * 2.0;
    }

    void AddPracticeOrder(Lesson lesson)
    {
        double beat = NextBeat(minLeadBeats);
        Ticket ticket = conductor.AddOrder(lesson.recipe, beat) ?? conductor.AddOrder(lesson.recipe, beat + 2.0);
        if (ticket != null) lessonTickets.Add(ticket);
        replaying = false;
    }

    bool HasUnfinished()
    {
        foreach (Ticket t in lessonTickets)
            if (!t.IsFinished) return true;
        return false;
    }

    // a step of a move this lesson counts is still to come in its orders
    bool HasPendingTargets(Lesson lesson)
    {
        foreach (Ticket t in lessonTickets)
            foreach (Note n in t.notes)
                if (!n.judged && TargetFor(lesson, n) != null) return true;
        return false;
    }

    // another order is needed: some move can't reach its reps with the steps still to come
    bool Needed(Lesson lesson)
    {
        foreach (Target target in lesson.targets)
        {
            int pending = 0;
            foreach (Ticket t in lessonTickets)
                foreach (Note n in t.notes)
                    if (!n.judged && Matches(target, n)) pending++;
            if (target.hits + pending < target.reps) return true;
        }
        return false;
    }

    static bool Learned(Lesson lesson)
    {
        foreach (Target t in lesson.targets)
            if (t.hits < t.reps) return false;
        return true;
    }

    static Target TargetFor(Lesson lesson, Note note)
    {
        foreach (Target t in lesson.targets)
            if (Matches(t, note)) return t;
        return null;
    }

    static bool Matches(Target target, Note note) =>
        note.type == target.type && (target.direction == SwipeDirection.None || note.direction == target.direction);

    // ---------- Tools ----------

    static Tool ToolFor(ActionType type) =>
        type is ActionType.Stir or ActionType.Flick or ActionType.Flip ? Tool.Spoon : Tool.Knife;

    // only with a headset on: the keyboard debug controls can't hold anything
    bool GrabCheck
    {
        get
        {
            if (!requireGrab) return false;
            var xr = UnityEngine.XR.Management.XRGeneralSettings.Instance;
            return xr != null && xr.Manager != null && xr.Manager.activeLoader != null;
        }
    }

    bool Holding(Tool tool)
    {
        XRBaseInteractable grab = tool == Tool.Knife ? knife : spoon;
        return grab == null || grab.isSelected;
    }

    // "" when the player holds every tool the lesson's recipe uses, else what to pick up
    string MissingTools(Lesson lesson)
    {
        if (!GrabCheck) return "";
        bool k = lesson.needsKnife && !Holding(Tool.Knife), s = lesson.needsSpoon && !Holding(Tool.Spoon);
        return k && s ? "the KNIFE and the SPOON" : k ? "the KNIFE" : s ? "the SPOON" : "";
    }

    // ---------- Lessons ----------

    bool LoadLessons()
    {
        lessons.Clear();
        TutorialFile file = JsonUtility.FromJson<TutorialFile>(tutorialChart.text);
        if (file == null || file.lessons.Count == 0)
        {
            Debug.LogError($"{tutorialChart.name}: no lessons in the tutorial chart", this);
            return false;
        }

        foreach (LessonData data in file.lessons)
        {
            Recipe recipe = file.recipes.Find(r => r.name == data.recipe);
            if (recipe == null)
            {
                Debug.LogError($"{tutorialChart.name}: lesson '{data.title}' uses unknown recipe '{data.recipe}', skipping", this);
                continue;
            }
            Ticket sample = ChartLoader.BuildTicket(recipe, 0, 1, tutorialChart.name, null);
            if (sample == null) continue;

            var lesson = new Lesson { data = data, recipe = recipe };
            foreach (Note n in sample.notes)
            {
                if (ToolFor(n.type) == Tool.Knife) lesson.needsKnife = true;
                else lesson.needsSpoon = true;
            }

            foreach (TargetData t in data.targets)
            {
                if (!Enum.TryParse(t.action, true, out ActionType type) || !Enum.IsDefined(typeof(ActionType), type))
                {
                    Debug.LogError($"{tutorialChart.name}: lesson '{data.title}' has unknown action '{t.action}'", this);
                    continue;
                }
                SwipeDirection direction = SwipeDirection.None;
                if (!string.IsNullOrEmpty(t.direction) && !Enum.TryParse(t.direction, true, out direction))
                    Debug.LogWarning($"{tutorialChart.name}: lesson '{data.title}' has unknown direction '{t.direction}', counting either way", this);
                var target = new Target { type = type, direction = direction, reps = Mathf.Max(1, t.reps) };
                if (!sample.notes.Exists(n => Matches(target, n)))
                {
                    Debug.LogError($"{tutorialChart.name}: lesson '{data.title}': recipe '{recipe.name}' has no '{t.action}' step to practice", this);
                    continue;
                }
                lesson.targets.Add(target);
            }
            if (lesson.targets.Count > 0) lessons.Add(lesson);
        }
        return lessons.Count > 0;
    }

    // ---------- Panel ----------

    void Flash(string line, Color color, float seconds = 1.4f)
    {
        flashLine = line;
        flashColor = color;
        flashUntil = Time.time + seconds;
    }

    void ShowPanel()
    {
        if (!panel.gameObject.activeSelf)
        {
            panel.gameObject.SetActive(true);
            Face(panel.transform, panelPosition);
        }

        static string Hex(Color c) => ColorUtility.ToHtmlStringRGB(c);
        var sb = new System.Text.StringBuilder();

        if (phase == Phase.Done)
        {
            sb.Append($"<size=140%><b><color=#{Hex(titleColor)}>Tutorial complete!</color></b></size>\n");
            sb.Append("Pick a song and start cooking!");
        }
        else
        {
            Lesson lesson = lessons[current];
            sb.Append($"<size=70%><color=#{Hex(titleColor)}>{current + 1} / {lessons.Count}</color></size>  ");
            sb.Append($"<size=140%><b>{lesson.data.title}</b></size>\n");
            sb.Append($"<size=85%>{lesson.data.text}</size>\n");

            string now = phase switch
            {
                Phase.Grab => $"Grab {MissingTools(lesson)}\n<size=70%>(squeeze the grip button)</size>",
                Phase.Watch => replaying ? "Watch again..." : "Watch the ghost...",
                _ => "Your turn! Copy the ghost",
            };
            sb.Append($"<b><color=#{Hex(titleColor)}>{now}</color></b>\n");

            foreach (Target t in lesson.targets)
            {
                sb.Append("<size=110%>");
                if (lesson.targets.Count > 1) sb.Append($"<size=70%>{Label(t.type, t.direction)}</size> ");
                for (int i = 0; i < t.reps; i++)
                    sb.Append(i < t.hits ? $"<color=#{Hex(doneColor)}>●</color>" : "<color=#888888>○</color>");
                sb.Append("</size>   ");
            }
        }

        if (Time.time < flashUntil && !string.IsNullOrEmpty(flashLine))
            sb.Append($"\n<b><color=#{Hex(flashColor)}>{flashLine}</color></b>");

        string s = sb.ToString();
        if (panel.text != s) panel.text = s;
    }

    static string Label(Note note) => Label(note.type, note.direction);

    static string Label(ActionType type, SwipeDirection direction) => type switch
    {
        ActionType.Chop => "CHOP",
        ActionType.ChopSwipe => direction == SwipeDirection.Right ? "SWIPE RIGHT" : direction == SwipeDirection.Left ? "SWIPE LEFT" : "SWIPE",
        ActionType.Stir => "STIR",
        ActionType.Flick => "FLICK UP",
        ActionType.Flip => "FLIP UP",
        ActionType.Smack => "SMACK",
        _ => type.ToString().ToUpperInvariant(),
    };

    // ---------- Guides: ghost tools, station cues, arrows ----------

    void UpdateGuides()
    {
        if (!sceneBuilt) return;
        double spb = conductor.Song.SecondsPerBeat;
        double now = conductor.SongTime;
        bool grab = phase == Phase.Grab;

        // the steps to show: the ghost's demo while watching, the real orders while practicing
        Note knifeNote = null, spoonNote = null, boardNote = null, potNote = null, plateNote = null;
        if (phase == Phase.Watch && demo != null) Pick(demo.notes, false);
        else if (phase == Phase.Practice) foreach (Ticket t in lessonTickets) Pick(t.notes, true);

        void Pick(List<Note> notes, bool real)
        {
            foreach (Note n in notes)
            {
                if (real && n.judged) continue;
                if (now < n.time - cueLeadBeats * spb || now > n.endTime + 0.6 * spb) continue;
                if (ToolFor(n.type) == Tool.Knife) knifeNote ??= n; else spoonNote ??= n;
                switch (n.type)
                {
                    case ActionType.Chop or ActionType.ChopSwipe: boardNote ??= n; break;
                    case ActionType.Stir or ActionType.Flick: potNote ??= n; break;
                    default: plateNote ??= n; break;
                }
            }
        }

        float alpha = phase == Phase.Watch ? ghostAlphaWatch : ghostAlphaPractice;
        DriveGhost(knifeGhost, knifeNote, now, spb, alpha);
        DriveGhost(spoonGhost, spoonNote, now, spb, alpha);
        ShowCue(boardCue, boardNote);
        ShowCue(potCue, potNote);
        ShowCue(plateCue, plateNote);

        // arrows over the tools that aren't in hand: all the lesson needs while waiting, else when a step needs one
        Lesson lesson = phase == Phase.Done ? null : lessons[current];
        bool check = lesson != null && GrabCheck;
        bool needKnife = check && !Holding(Tool.Knife) && (grab ? lesson.needsKnife : knifeNote != null);
        bool needSpoon = check && !Holding(Tool.Spoon) && (grab ? lesson.needsSpoon : spoonNote != null);
        DriveArrow(knifeArrow, knife, needKnife);
        DriveArrow(spoonArrow, spoon, needSpoon);
    }

    void ShowCue(Cue cue, Note note)
    {
        if (cue == null) return;
        bool show = note != null;
        if (cue.text.gameObject.activeSelf != show) cue.text.gameObject.SetActive(show);
        if (!show) return;
        Face(cue.text.transform, cue.anchor);
        Color c = styles != null ? styles.Get(note.type).color : titleColor;
        string s = $"<color=#{ColorUtility.ToHtmlStringRGB(c)}>{Label(note)}</color>";
        if (cue.text.text != s) cue.text.text = s;
        float beatsOff = Mathf.Abs((float)((conductor.SongTime - note.time) / conductor.Song.SecondsPerBeat));
        cue.text.transform.localScale = Vector3.one * (1f + 0.15f * Mathf.Max(0f, 1f - beatsOff * 3f)); // pops on the beat
    }

    void DriveArrow(Transform arrow, XRBaseInteractable tool, bool show)
    {
        if (arrow == null) return;
        if (arrow.gameObject.activeSelf != show) arrow.gameObject.SetActive(show);
        if (!show || tool == null) return;
        Bounds b = ToolBounds(tool);
        float bob = 0.04f * (0.5f + 0.5f * Mathf.Sin(Time.time * 6f));
        arrow.position = new Vector3(b.center.x, b.max.y + 0.04f + bob, b.center.z);
        Vector3 away = Flat(arrow.position - Head);
        if (away.sqrMagnitude > 1e-4f) arrow.rotation = Quaternion.LookRotation(away, Vector3.up); // label readable
    }

    static Bounds ToolBounds(XRBaseInteractable tool)
    {
        Bounds b = new(tool.transform.position, Vector3.zero);
        bool first = true;
        foreach (MeshRenderer r in tool.GetComponentsInChildren<MeshRenderer>())
        {
            if (first) { b = r.bounds; first = false; }
            else b.Encapsulate(r.bounds);
        }
        return b;
    }

    // places a ghost tool for the step (hidden when there's none), on the step's own timing
    void DriveGhost(Ghost ghost, Note note, double now, double spb, float alpha)
    {
        if (ghost == null) return;
        bool show = note != null;
        if (ghost.root.gameObject.activeSelf != show) ghost.root.gameObject.SetActive(show);
        if (!show) return;

        float s = (float)((now - note.time) / spb);            // beats from the step
        float len = (float)((note.endTime - note.time) / spb); // hold steps: their length
        Pose(note, s, out Vector3 tip, out Vector3 fwd, out Vector3 up);

        Quaternion rot = Quaternion.LookRotation(fwd, up);
        ghost.root.SetPositionAndRotation(tip - rot * ghost.tipLocal, rot);

        float fadeIn = Mathf.Clamp01((s + cueLeadBeats) / 0.4f);
        float fadeOut = Mathf.Clamp01((len + 0.6f - s) / 0.3f);
        SetAlpha(ghost, alpha * Mathf.Min(fadeIn, fadeOut));
    }

    // where the tool's working point is, and which way it points, `s` beats from the step
    void Pose(Note note, float s, out Vector3 tip, out Vector3 fwd, out Vector3 up)
    {
        switch (note.type)
        {
            case ActionType.Chop:
            {
                // lift, then strike straight down through the ingredient (on its cut line) on the beat
                float h = s < -0.45f ? Mathf.Lerp(0.05f, 0.22f, Smooth((s + 1.5f) / 0.8f))
                        : s < 0f ? Mathf.Lerp(0.22f, 0f, Sq((s + 0.45f) / 0.45f))
                        : Mathf.Lerp(0f, 0.08f, Smooth(s / 0.6f));
                ChopTarget(note, out Vector3 at, out Vector3 across);
                tip = at + Vector3.up * h;
                fwd = across; up = Vector3.up; // edge down
                break;
            }
            case ActionType.ChopSwipe:
            {
                // low over the board, then a fast sweep across it toward the pot / plate
                float d = note.direction == SwipeDirection.Right ? 1f : -1f;
                float x = s < -0.35f ? -0.26f : Mathf.Lerp(-0.26f, 0.36f, Smooth((s + 0.35f) / 0.5f));
                float h = s < -0.35f ? Mathf.Lerp(0.12f, 0.025f, Smooth((s + 1.5f) / 1.1f)) : 0.025f + Mathf.Max(0f, s - 0.15f) * 0.1f;
                tip = BoardTop + Right(BoardTop) * (d * x) + Vector3.up * h;
                fwd = KnifeAcross; up = Vector3.up;
                break;
            }
            case ActionType.Stir:
            {
                // dip in, then circle (one turn a beat) for the whole step
                Vector3 c = PotCenter;
                float a = Mathf.Max(0f, s) * Mathf.PI * 2f;
                Vector3 ring = c + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 0.09f - Vector3.up * 0.04f;
                tip = s < 0f ? Vector3.Lerp(ring + Vector3.up * 0.2f, ring, Smooth(s + 1f)) : ring;
                fwd = (Vector3.down + Away(c) * 0.35f).normalized; up = Away(c);
                break;
            }
            case ActionType.Flick:
            {
                // down in the soup, then up and out toward the waiter behind the stove
                Vector3 c = PotCenter, away = Away(c);
                Vector3 low = c - Vector3.up * 0.05f, high = c + Vector3.up * 0.38f + away * 0.22f;
                float u = s < -0.3f ? 0f : Smooth((s + 0.3f) / 0.45f);
                tip = s < -0.3f ? Vector3.Lerp(c + Vector3.up * 0.14f, low, Smooth((s + 1.5f) / 0.9f)) : Vector3.Lerp(low, high, u);
                fwd = Vector3.Slerp((Vector3.down + away * 0.3f).normalized, (Vector3.up + away).normalized, u);
                up = away;
                break;
            }
            case ActionType.Flip:
            {
                // spoon under the near rim of the plate, then scoop up through it
                Vector3 p = plateRest, away = Away(p);
                Vector3 under = p - away * 0.12f - Vector3.up * 0.01f, top = p + Vector3.up * 0.32f + away * 0.03f;
                float u = s < -0.3f ? 0f : Smooth((s + 0.3f) / 0.45f);
                tip = s < -0.3f ? Vector3.Lerp(under + Vector3.up * 0.15f, under, Smooth((s + 1.5f) / 0.9f)) : Vector3.Lerp(under, top, u);
                fwd = Vector3.Slerp((away + Vector3.down * 0.4f).normalized, (Vector3.up + away * 0.5f).normalized, u);
                up = Vector3.up;
                break;
            }
            default: // Smack
            {
                // swing in from the near side through the floating plate, toward the waiter
                Vector3 f = plateRest + Vector3.up * plateFloat;
                Vector3 away = Away(f), right = Right(f);
                Vector3 start = f - away * 0.32f - right * 0.12f + Vector3.up * 0.04f, end = f + away * 0.22f + right * 0.08f;
                tip = s < -0.3f ? start : Vector3.Lerp(start, end, Smooth((s + 0.3f) / 0.45f));
                Vector3 swing = (end - start).normalized;
                // the FLAT of the blade leads, like a paddle: the blade points out to the side (and a bit up),
                // across the swing, with its spine up, so its face is what meets the plate
                Vector3 side = Vector3.Cross(Vector3.up, swing).normalized;
                Vector3 facing = Camera.main != null ? Flat(Camera.main.transform.forward) : right;
                if (Vector3.Dot(side, facing) < 0f) side = -side; // blade pointing forward, handle by the player
                fwd = Vector3.ProjectOnPlane(side + Vector3.up * 0.5f, swing).normalized;
                up = Vector3.Cross(swing, fwd).normalized;
                if (up.y < 0f) up = -up;
                break;
            }
        }
    }

    Vector3 Head => Camera.main != null ? Camera.main.transform.position : Vector3.up * 1.4f;

    Vector3 Away(Vector3 point)
    {
        Vector3 a = Flat(point - Head);
        return a.sqrMagnitude > 1e-4f ? a.normalized : Vector3.forward;
    }

    // the knife over the board: pointing away across it, turned a little so the player sees its face, not its edge
    Vector3 KnifeAcross => Quaternion.AngleAxis(30f, Vector3.up) * Away(BoardTop);

    // Where the ghost chops for a chop step, and which way the blade points. A real order's chops each go to one of
    // the ingredients on the board (its next cut line, the rightmost one not taken by another chop yet), so the
    // ghost strikes right where the player has to. The demo has no ingredients: its chops are spread across the board.
    class ChopAim { public SliceableIngredient.Line line; public Vector3 point, axis; }
    readonly Dictionary<Note, ChopAim> chopAims = new();

    void ChopTarget(Note note, out Vector3 at, out Vector3 across)
    {
        // the blade cuts across the ingredient's axis, turned a little so the player sees its face
        static Vector3 Across(Vector3 axis, Vector3 away)
        {
            Vector3 a = Vector3.Cross(Vector3.up, Flat(axis)).normalized;
            if (a.sqrMagnitude < 1e-4f) a = away;
            if (Vector3.Dot(a, away) < 0f) a = -a;
            return Quaternion.AngleAxis(20f, Vector3.up) * a;
        }
        Vector3 away = Away(BoardTop);

        if (demo != null && note.ticket == demo)
        {
            int index = 0, count = 0;
            foreach (Note n in demo.notes)
            {
                if (n.type != ActionType.Chop) continue;
                if (n == note) index = count;
                count++;
            }
            float x = count > 1 ? Mathf.Lerp(0.18f, -0.18f, index / (float)(count - 1)) : 0f;
            at = BoardTop + Right(BoardTop) * x;
            across = Across(Right(BoardTop), away);
            return;
        }

        // aim once the ingredients are there; again if the one aimed at went away (a last order's, cleared) before the chop
        if (!chopAims.TryGetValue(note, out ChopAim aim) || (aim.line.piece == null && !note.judged)) aim = AimChop(note) ?? aim;
        if (aim != null)
        {
            if (aim.line != null && aim.line.piece != null)
            {
                // follow the line while it's there (the pieces can shift); keep its last spot once it's cut
                Transform piece = aim.line.piece.transform;
                aim.point = piece.TransformPoint(new Vector3(aim.line.x, 0f, 0f));
                aim.axis = piece.TransformDirection(Vector3.right);
            }
            at = new Vector3(aim.point.x, BoardTop.y, aim.point.z);
            across = Across(aim.axis, away);
            return;
        }
        at = BoardTop;
        across = KnifeAcross;
    }

    // picks the cut line for a chop step: on the board, not already aimed at by another chop still to come
    ChopAim AimChop(Note note)
    {
        Vector3 right = Right(BoardTop);
        SliceableIngredient.Line best = null;
        float bestX = float.MinValue;
        foreach (SliceableIngredient ing in SliceableIngredient.All)
        {
            if (ing == null || ing.Taken) continue;
            foreach (SliceableIngredient.Line line in ing.Lines)
            {
                if (line.piece == null || IsAimedAt(line, note)) continue;
                Vector3 p = line.piece.transform.TransformPoint(new Vector3(line.x, 0f, 0f));
                Vector3 off = Flat(p - BoardTop);
                if (off.magnitude > 0.45f) continue; // not on the board (e.g. a waiting order's, pushed aside)
                float x = Vector3.Dot(off, right);
                if (x > bestX) { bestX = x; best = line; }
            }
        }
        if (best == null) return null;
        var aim = new ChopAim { line = best };
        chopAims[note] = aim;
        return aim;
    }

    bool IsAimedAt(SliceableIngredient.Line line, Note except)
    {
        foreach (var (n, aim) in chopAims)
            if (n != except && !n.judged && aim.line == line) return true;
        return false;
    }

    Vector3 Right(Vector3 point) => Vector3.Cross(Vector3.up, Away(point));
    static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);
    static float Smooth(float t) => Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t));
    static float Sq(float t) { t = Mathf.Clamp01(t); return t * t; }

    Vector3 boardTop, plateRest; // where the plate sits on the station (the plate itself flies off to the waiter)
    Vector3 BoardTop => boardTop;
    Vector3 PotCenter => pot != null ? pot.position + Vector3.up * potSurface : Vector3.zero;

    void SetAlpha(Ghost ghost, float a)
    {
        if (Mathf.Abs(a - ghost.alpha) < 0.01f) return;
        ghost.alpha = a;
        Color c = ghostColor;
        c.a = a;
        ghost.block.SetColor("_BaseColor", c);
        ghost.block.SetColor("_Color", c);
        foreach (Renderer r in ghost.renderers) r.SetPropertyBlock(ghost.block);
    }

    void Face(Transform t, Vector3 position)
    {
        Vector3 away = position - Head;
        t.SetPositionAndRotation(position, Quaternion.LookRotation(away.sqrMagnitude > 1e-4f ? away : Vector3.forward, Vector3.up));
    }

    void HideAll()
    {
        if (panel != null) panel.gameObject.SetActive(false);
        if (knifeGhost != null) knifeGhost.root.gameObject.SetActive(false);
        if (spoonGhost != null) spoonGhost.root.gameObject.SetActive(false);
        if (knifeArrow != null) knifeArrow.gameObject.SetActive(false);
        if (spoonArrow != null) spoonArrow.gameObject.SetActive(false);
        foreach (Cue c in new[] { boardCue, potCue, plateCue })
            if (c != null) c.text.gameObject.SetActive(false);
    }

    // ---------- Building the guides ----------

    void BuildScene()
    {
        if (sceneBuilt) return;
        sceneBuilt = true;

        boardTop = board != null ? board.position : Vector3.zero;
        Renderer boardRenderer = board != null ? board.GetComponentInChildren<Renderer>() : null;
        if (boardRenderer != null) boardTop = new Vector3(boardRenderer.bounds.center.x, boardRenderer.bounds.max.y, boardRenderer.bounds.center.z);

        plateRest = plate != null ? plate.position : Vector3.zero;

        if (knife != null && blade == null) blade = knife.GetComponentInChildren<Blade>();
        if (spoon != null && spoonTip == null)
        {
            var tipField = typeof(SpoonGrabInteractable).GetField("bowlTip", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            if (spoon is SpoonGrabInteractable && tipField != null) spoonTip = tipField.GetValue(spoon) as Transform;
        }

        Material ghostMat = ghostMaterial != null ? ghostMaterial : FallbackMaterial(true);
        if (knife != null && knifeHandle != null && blade != null && blade.EdgeBase != null && blade.EdgeTip != null)
        {
            Vector3 edge = (blade.EdgeBase.position + blade.EdgeTip.position) * 0.5f;
            knifeGhost = BuildGhost("Ghost knife", knife.transform, knifeHandle.position, knifeHandle.rotation, edge, ghostMat);
        }
        else Debug.LogWarning("Tutorial: knife, its handle or its blade edge isn't set; no ghost knife", this);

        if (spoon != null && spoonTip != null)
        {
            Vector3 root = spoon.transform.position, axis = spoonTip.position - root;
            Quaternion frame = Quaternion.LookRotation(axis, Vector3.ProjectOnPlane(spoon.transform.up, axis));
            spoonGhost = BuildGhost("Ghost spoon", spoon.transform, root, frame, spoonTip.position, ghostMat);
        }
        else Debug.LogWarning("Tutorial: spoon or its tip isn't set; no ghost spoon", this);

        Material arrowMat = arrowMaterial != null ? arrowMaterial : FallbackMaterial(false);
        Mesh arrowMesh = ArrowMesh();
        knifeArrow = BuildArrow("Grab arrow (knife)", arrowMesh, arrowMat, "KNIFE");
        spoonArrow = BuildArrow("Grab arrow (spoon)", arrowMesh, arrowMat, "SPOON");

        boardCue = BuildCue("Cue (board)", boardTop + Vector3.up * 0.34f - Away(boardTop) * 0.12f); // in front of the ticket rail
        potCue = BuildCue("Cue (pot)", PotCenter + Vector3.up * 0.42f);
        plateCue = BuildCue("Cue (plate)", plateRest + Vector3.up * (plateFloat + 0.28f));
        HideAll();
    }

    Ghost BuildGhost(string name, Transform tool, Vector3 framePos, Quaternion frameRot, Vector3 tipWorld, Material mat)
    {
        var root = new GameObject(name).transform;
        root.SetParent(transform, false);
        Quaternion inv = Quaternion.Inverse(frameRot);
        var renderers = new List<Renderer>();
        foreach (MeshRenderer src in tool.GetComponentsInChildren<MeshRenderer>())
        {
            var filter = src.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null || !src.enabled) continue;
            var part = new GameObject(src.name);
            part.transform.SetParent(root, false);
            part.transform.localPosition = inv * (src.transform.position - framePos);
            part.transform.localRotation = inv * src.transform.rotation;
            part.transform.localScale = src.transform.lossyScale;
            part.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
            var r = part.AddComponent<MeshRenderer>();
            var mats = new Material[src.sharedMaterials.Length];
            for (int i = 0; i < mats.Length; i++) mats[i] = mat;
            r.sharedMaterials = mats;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            renderers.Add(r);
        }
        root.gameObject.SetActive(false);
        return new Ghost
        {
            root = root,
            tipLocal = inv * (tipWorld - framePos),
            block = new MaterialPropertyBlock(),
            renderers = renderers.ToArray(),
        };
    }

    Transform BuildArrow(string name, Mesh mesh, Material mat, string label)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var shape = new GameObject("Arrow");
        shape.transform.SetParent(go.transform, false);
        shape.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = shape.AddComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        var block = new MaterialPropertyBlock();
        block.SetColor("_BaseColor", titleColor);
        block.SetColor("_Color", titleColor);
        r.SetPropertyBlock(block);

        TextMeshPro text = MakeText("Label", go.transform, 0.32f, new Vector2(0.6f, 0.2f));
        text.alignment = TextAlignmentOptions.Bottom;
        text.text = $"<b>GRAB\nthe {label}</b>";
        text.color = titleColor;
        text.transform.localPosition = new Vector3(0f, 0.27f, 0f); // above the shaft
        text.gameObject.SetActive(true);
        go.SetActive(false);
        return go.transform;
    }

    Cue BuildCue(string name, Vector3 anchor)
    {
        TextMeshPro text = MakeText(name, transform, cueFontSize, new Vector2(1f, 0.3f));
        text.alignment = TextAlignmentOptions.Center;
        text.fontStyle = FontStyles.Bold;
        return new Cue { text = text, anchor = anchor };
    }

    static TextMeshPro MakeText(string name, Transform parent, float size, Vector2 box)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var text = go.AddComponent<TextMeshPro>();
        text.fontSize = size;
        text.textWrappingMode = TextWrappingModes.Normal;
        text.rectTransform.sizeDelta = box;
        text.outlineWidth = 0.2f;
        text.outlineColor = new Color32(0, 0, 0, 230);
        text.renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        go.SetActive(false);
        return text;
    }

    // a downward arrow: a cone with its point at the origin and a shaft above it
    static Mesh ArrowMesh()
    {
        const int sides = 16;
        const float coneH = 0.07f, coneR = 0.04f, shaftR = 0.014f, shaftTop = 0.15f;
        var v = new List<Vector3>();
        var tris = new List<int>();

        void Ring(float y, float r)
        {
            for (int i = 0; i < sides; i++)
            {
                float a = i * Mathf.PI * 2f / sides;
                v.Add(new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r));
            }
        }
        void Cap(int ring, float y)
        {
            int c = v.Count;
            v.Add(new Vector3(0f, y, 0f));
            for (int i = 0; i < sides; i++) tris.AddRange(new[] { c, ring + (i + 1) % sides, ring + i });
        }

        v.Add(Vector3.zero); // the point
        int coneBase = v.Count;
        Ring(coneH, coneR);
        for (int i = 0; i < sides; i++) tris.AddRange(new[] { 0, coneBase + i, coneBase + (i + 1) % sides });
        Cap(coneBase, coneH);
        int shaftLo = v.Count;
        Ring(coneH, shaftR);
        int shaftHi = v.Count;
        Ring(shaftTop, shaftR);
        for (int i = 0; i < sides; i++)
        {
            int j = (i + 1) % sides;
            tris.AddRange(new[] { shaftLo + i, shaftHi + i, shaftHi + j, shaftLo + i, shaftHi + j, shaftLo + j });
        }
        Cap(shaftHi, shaftTop);

        var mesh = new Mesh { name = "Tutorial arrow" };
        mesh.SetVertices(v);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    static Material FallbackMaterial(bool transparent)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        var m = new Material(shader);
        m.SetFloat("_Cull", 0f); // two-sided: the winding doesn't matter
        if (transparent && m.HasProperty("_Surface"))
        {
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        }
        return m;
    }

    // ---------- Metronome ----------

    void Metronome()
    {
        double spb = conductor.Song.SecondsPerBeat;
        long beat = (long)Math.Floor(conductor.SongTime / spb + 1e-4);
        if (beat == lastClickBeat) return;
        lastClickBeat = beat;
        if (clickVolume <= 0f) return;
        bool downbeat = ((beat % 4) + 4) % 4 == 0;
        clickSource.PlayOneShot(downbeat ? accent : click, clickVolume * (downbeat ? 1f : 0.7f));
    }

    static AudioClip MakeClick(string name, float frequency)
    {
        const int rate = 44100;
        int samples = rate / 25; // 40 ms
        var data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / rate;
            data[i] = Mathf.Sin(2f * Mathf.PI * frequency * t) * Mathf.Exp(-t * 90f);
        }
        AudioClip clip = AudioClip.Create(name, samples, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }
}
