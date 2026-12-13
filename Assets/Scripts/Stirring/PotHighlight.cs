using System.Collections.Generic;
using UnityEngine;

// Lights up the pot itself when it's time to stir, the same way ingredients glow on the board before a chop:
//   Coming up:  a glow shell over the pot's walls fades in over the beats before a stir note, brightest on its
//               start, pulsing with the beat.
//   Stirring:   while the note runs it stays lit, turning from white to gold as more of the note is stirred,
//               and a ripple spreads across the soup on every beat (bright while the player is stirring, faint
//               when they aren't, as a "stir now!" nudge).
//   Result:     a gold flash when the stir is completed, a red one when it's missed.
// Lives on the pot. Needs the glow material (Art/Chop/IngredientGlow, the ChopHop/Glow Shell shader).
public class PotHighlight : MonoBehaviour
{
    [SerializeField] Conductor conductor;
    [SerializeField] StirDetector stirDetector;
    [SerializeField] PotContents contents;
    [Tooltip("Additive glow shell material (e.g. Art/Chop/IngredientGlow).")]
    [SerializeField] Material glowMaterial;
    [Tooltip("The pot's own meshes to light up. Empty = every renderer under this object except the soup and swirl.")]
    [SerializeField] List<Renderer> potRenderers = new();
    [Tooltip("Renderers under the pot that are never lit (the soup, the swirl).")]
    [SerializeField] List<Renderer> exclude = new();

    [Header("Glow")]
    [Tooltip("Beats before a stir note that the pot starts to glow.")]
    [SerializeField, Min(0.1f)] float leadBeats = 2f;
    [SerializeField, Range(0f, 1f)] float glowStart = 0.35f;
    [Tooltip("Glow while the note runs, before the beat pulse.")]
    [SerializeField, Range(0f, 1.5f)] float holdGlow = 0.8f;
    [SerializeField, Range(0f, 1f)] float beatPulse = 0.35f;
    [SerializeField, Min(0.1f)] float fadeSpeed = 6f;
    [SerializeField] Color comingColor = Color.white;
    [SerializeField] Color stirredColor = new(1f, 0.78f, 0.2f);

    [Header("Result flash")]
    [SerializeField] Color hitColor = new(1f, 0.85f, 0.25f);
    [SerializeField] Color missColor = new(1f, 0.2f, 0.15f);
    [SerializeField, Min(0.05f)] float flashTime = 0.6f;
    [SerializeField, Range(0f, 2f)] float flashIntensity = 1.5f;

    [Header("Beat ripples")]
    [Tooltip("Ring material (e.g. Art/Chop/SpawnMarker). Empty = no ripples.")]
    [SerializeField] Material rippleMaterial;
    [SerializeField] Color rippleColor = new(1f, 0.85f, 0.4f, 0.9f);
    [SerializeField, Range(0f, 1f)] float idleRippleAlpha = 0.35f;
    [SerializeField, Min(0.01f)] float rippleSize = 0.3f;

    static readonly int IntensityId = Shader.PropertyToID("_Intensity");
    static readonly int ColorId = Shader.PropertyToID("_Color");
    static readonly int OutlineColorId = Shader.PropertyToID("_OutlineColor");

    readonly List<MeshRenderer> shells = new();
    MaterialPropertyBlock block;
    float glow, shown = -1f;
    Color shownColor;
    float flashStart = -10f;
    Color flashColor;
    int nextNote;      // index into Song.notes: next stir note not yet over
    long lastRippleBeat = long.MinValue;

    // what the pot is showing, for anything else that wants to match it
    public float Glow => glow;

    void Awake()
    {
        block = new MaterialPropertyBlock();
        if (potRenderers.Count == 0)
            foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
                if (!exclude.Contains(r) && r is MeshRenderer) potRenderers.Add(r);
        BuildShells();
        Apply(0f, comingColor);
    }

    void BuildShells()
    {
        if (glowMaterial == null) return;
        foreach (Renderer r in potRenderers)
        {
            if (r == null || !r.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null) continue;
            var go = new GameObject("Stir glow");
            go.layer = r.gameObject.layer;
            go.transform.SetParent(r.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
            var shell = go.AddComponent<MeshRenderer>();
            shell.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            shell.receiveShadows = false;
            var mats = new Material[Mathf.Max(1, filter.sharedMesh.subMeshCount)];
            for (int i = 0; i < mats.Length; i++) mats[i] = glowMaterial;
            shell.sharedMaterials = mats;
            shell.enabled = false;
            shells.Add(shell);
        }
    }

    void OnEnable()
    {
        if (conductor == null) return;
        conductor.NoteHit += OnNoteHit;
        conductor.NoteMissed += OnNoteMissed;
        conductor.SongStarted += OnSongStarted;
    }

    void OnDisable()
    {
        if (conductor == null) return;
        conductor.NoteHit -= OnNoteHit;
        conductor.NoteMissed -= OnNoteMissed;
        conductor.SongStarted -= OnSongStarted;
    }

    void OnSongStarted()
    {
        nextNote = 0;
        glow = 0f;
        flashStart = -10f;
        lastRippleBeat = long.MinValue;
    }

    void OnNoteHit(Note note, double delta)
    {
        if (!AtPot(note.type)) return;
        Flash(hitColor);
    }

    void OnNoteMissed(Note note)
    {
        if (!AtPot(note.type)) return;
        Flash(missColor);
    }

    void Flash(Color color)
    {
        flashStart = Time.time;
        flashColor = color;
    }

    void Update()
    {
        float target = 0f;
        Color color = comingColor;

        if (conductor != null && conductor.IsPlaying && conductor.Song != null)
        {
            double spb = conductor.Song.SecondsPerBeat;
            double now = conductor.VisualTime;
            double beat = now / spb;
            float beatPhase = (float)(beat - System.Math.Floor(beat));
            float pulse = 1f - beatPulse * beatPhase;

            Note note = CurrentStir(now);
            if (note != null)
            {
                if (now < note.time)
                {
                    float beatsLeft = (float)((note.time - now) / spb);
                    if (beatsLeft <= leadBeats)
                        target = Mathf.Lerp(glowStart, 1f, 1f - Mathf.Clamp01(beatsLeft / leadBeats)) * pulse;
                }
                else
                {
                    float covered = conductor.HoldCoverage(note);
                    target = holdGlow * pulse;
                    color = Color.Lerp(comingColor, stirredColor, covered);
                    Ripple(beat, note);
                }
            }
        }

        glow = Mathf.MoveTowards(glow, target, Time.deltaTime * fadeSpeed);

        // the result flash rides over everything, then fades back to whatever the pot is showing
        float intensity = glow;
        float f = (Time.time - flashStart) / flashTime;
        if (f >= 0f && f < 1f)
        {
            float k = 1f - f * f;
            intensity = Mathf.Max(intensity, flashIntensity * k);
            color = Color.Lerp(color, flashColor, k);
        }
        Apply(intensity, color);
    }

    // stirring, and the flick that serves the soup, both happen at the pot
    static bool AtPot(ActionType type) => type is ActionType.Stir or ActionType.Flick;

    // the pot note (stir or flick) coming up or running now (skips past ones that are over)
    Note CurrentStir(double now)
    {
        var notes = conductor.Song.notes;
        while (nextNote < notes.Count && (!AtPot(notes[nextNote].type) || notes[nextNote].judged))
            nextNote++;
        if (nextNote >= notes.Count) return null;
        Note n = notes[nextNote];
        return n.time - now <= leadBeats * conductor.Song.SecondsPerBeat ? n : null;
    }

    // a ring across the soup on every beat of a running stir note
    void Ripple(double beat, Note note)
    {
        if (rippleMaterial == null) return;
        long whole = (long)System.Math.Floor(beat + 1e-4);
        if (whole == lastRippleBeat || whole < (long)System.Math.Floor(note.beat + 1e-4)) return;
        lastRippleBeat = whole;

        bool stirring = stirDetector != null && stirDetector.IsStirring;
        Color c = rippleColor;
        if (!stirring) c.a *= idleRippleAlpha;
        Vector3 center = contents != null ? contents.Center : transform.position;
        Vector3 up = contents != null ? contents.Up : transform.up;
        RingPulse.Spawn(rippleMaterial, center + up * 0.004f, up, c, rippleSize * (stirring ? 1f : 0.8f), 0.45f);
    }

    void Apply(float intensity, Color color)
    {
        if (Mathf.Abs(intensity - shown) < 0.004f && color == shownColor) return;
        shown = intensity;
        shownColor = color;
        bool on = intensity > 0.002f;
        block.SetFloat(IntensityId, intensity);
        block.SetColor(ColorId, color);
        block.SetColor(OutlineColorId, color);
        foreach (MeshRenderer shell in shells)
        {
            if (shell == null) continue;
            shell.enabled = on;
            if (on) shell.SetPropertyBlock(block);
        }
    }
}
