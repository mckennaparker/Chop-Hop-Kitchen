using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Haptics;

// Big, unmissable feedback for how the player is doing, in the world where they're looking:
//   Hit:          a "PERFECT!" / "GOOD" popup with the points, rising out of the station the action was at,
//                 and a burst of sparks (bigger, gold, for Perfects).
//   Miss:         a red "MISS" that shakes, a red flash at the edges of the view, a buzz in both hands and a
//                 dull sound. Losing a real combo adds a big "COMBO LOST" in front of the player.
//   Combo:        milestones ("20 COMBO!") and every multiplier step ("x4!") pop up in front of the player with a
//                 chime and a gold flash.
//   Fever:        "FEVER TIME!" fanfare; the edges of the view glow gold and pulse on every beat until it ends,
//                 hits pop in gold, and free actions show their bonus points.
// Everything is built at runtime: assign the references, materials and sounds and it runs by itself.
public class JudgementFeedback : MonoBehaviour
{
    [SerializeField] Conductor conductor;
    [SerializeField] ScoreKeeper score;
    [SerializeField] ActionStyles styles;

    [Header("Where actions happen (popups and sparks come out of these)")]
    [SerializeField] Transform chopAnchor;
    [SerializeField] Transform stirAnchor;
    [SerializeField] Transform plateAnchor;
    [Tooltip("Height above an anchor that popups start at (meters). Kept low so they don't cover the ticket's hit line.")]
    [SerializeField] float popupHeight = 0.06f;
    [Tooltip("How far station popups rise as they fade (meters).")]
    [SerializeField] float popupRise = 0.07f;
    [Tooltip("Size of the popups at the stations (the ones in front of the player have their own sizes).")]
    [SerializeField, Min(0.1f)] float stationPopupScale = 0.75f;

    [Header("Looks")]
    [Tooltip("Spark material: alpha-blended particles with a round texture (e.g. Art/UI/FeedbackSpark).")]
    [SerializeField] Material sparkMaterial;
    [Tooltip("Overlay material for the screen-edge flashes: alpha-blended, unlit (e.g. Art/UI/FeedbackOverlay).")]
    [SerializeField] Material overlayMaterial;
    [SerializeField] Color perfectColor = new(1f, 0.82f, 0.2f);
    [SerializeField] Color goodColor = new(0.45f, 0.9f, 0.5f);
    [SerializeField] Color missColor = new(1f, 0.22f, 0.18f);
    [SerializeField] Color feverColor = new(1f, 0.55f, 0.1f);
    [SerializeField, Min(0.1f)] float popupSize = 1f;
    [Tooltip("Combo popups every this many hits in a row.")]
    [SerializeField, Min(1)] int comboMilestone = 10;
    [Tooltip("Only combos at least this long make a big deal of being lost.")]
    [SerializeField, Min(1)] int comboLostMinimum = 5;

    [Header("Screen flashes")]
    [SerializeField, Range(0f, 1f)] float missFlashAlpha = 0.45f;
    [SerializeField, Range(0f, 1f)] float comboFlashAlpha = 0.3f;
    [SerializeField, Range(0f, 1f)] float feverGlowAlpha = 0.28f;
    [SerializeField, Range(0f, 1f)] float feverBeatAlpha = 0.18f;

    [Header("Haptics")]
    [SerializeField, Range(0f, 1f)] float missHaptic = 0.6f;
    [SerializeField, Min(0f)] float missHapticDuration = 0.15f;
    [SerializeField, Range(0f, 1f)] float feverHaptic = 0.8f;

    [Header("Sounds")]
    [SerializeField] AudioClip perfectClip;
    [SerializeField, Range(0f, 1f)] float perfectVolume = 0.25f;
    [SerializeField] AudioClip missClip;
    [SerializeField, Range(0f, 1f)] float missVolume = 0.6f;
    [SerializeField] AudioClip comboLostClip;
    [SerializeField, Range(0f, 1f)] float comboLostVolume = 0.6f;
    [SerializeField] AudioClip comboUpClip;
    [SerializeField, Range(0f, 1f)] float comboUpVolume = 0.5f;
    [SerializeField] AudioClip feverStartClip;
    [SerializeField, Range(0f, 1f)] float feverStartVolume = 0.8f;
    [SerializeField] AudioClip feverEndClip;
    [SerializeField, Range(0f, 1f)] float feverEndVolume = 0.5f;

    class Popup
    {
        public TextMeshPro text;
        public Vector3 origin, drift;
        public float start, life, scale, shake;
        public bool follow; // stays in front of the player's face
        public Vector3 viewOffset;
    }

    readonly List<Popup> live = new();
    readonly Stack<TextMeshPro> pool = new();
    ParticleSystem sparks;
    Renderer overlay;
    MaterialPropertyBlock overlayBlock;
    Color flashColor;
    float flashStart = -10f, flashAlpha, flashTime = 0.4f;
    AudioSource uiSource;
    HapticImpulsePlayer[] hands;
    Transform head;
    long lastFeverBeat = long.MinValue;
    float feverGlow;

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");

    void Awake()
    {
        uiSource = FeedbackUtil.CreateSource(transform, "Judgement sounds", false, 0f); // 2D: it's about the player
        hands = FindObjectsByType<HapticImpulsePlayer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        overlayBlock = new MaterialPropertyBlock();
        BuildSparks();
    }

    void OnEnable()
    {
        if (score == null) return;
        score.Scored += OnScored;
        score.Missed += OnMissed;
        score.ComboBroken += OnComboBroken;
        score.MultiplierRaised += OnMultiplierRaised;
        score.FreeActionScored += OnFreeAction;
        score.FeverStarted += OnFeverStarted;
        score.FeverEnded += OnFeverEnded;
    }

    void OnDisable()
    {
        if (score == null) return;
        score.Scored -= OnScored;
        score.Missed -= OnMissed;
        score.ComboBroken -= OnComboBroken;
        score.MultiplierRaised -= OnMultiplierRaised;
        score.FreeActionScored -= OnFreeAction;
        score.FeverStarted -= OnFeverStarted;
        score.FeverEnded -= OnFeverEnded;
    }

    // ---------- Events ----------

    void OnScored(Note note, int points)
    {
        bool perfect = note.result == Judgement.Perfect;
        bool fever = score.InFever;
        Color c = fever ? feverColor : perfect ? perfectColor : goodColor;
        string word = perfect ? "PERFECT!" : "GOOD";
        Vector3 at = AnchorFor(note.type);
        Spawn($"{word}\n<size=60%>+{points:N0}</size>", c, at, perfect ? 1.1f : 0.9f, 0.85f, 0f);
        Burst(at, c, fever ? 40 : perfect ? 26 : 12, perfect || fever ? 1.4f : 1f);
        if (perfect && perfectClip != null) uiSource.PlayOneShot(perfectClip, perfectVolume);

        int combo = score.Combo;
        if (combo >= comboMilestone && combo % comboMilestone == 0)
        {
            SpawnInView($"{combo} COMBO!", fever ? feverColor : perfectColor, new Vector3(0f, 0.22f, 1.4f), 1.3f, 1.1f);
            Flash(perfectColor, comboFlashAlpha * 0.6f, 0.35f);
            if (comboUpClip != null) uiSource.PlayOneShot(comboUpClip, comboUpVolume);
        }
    }

    void OnMissed(Note note, bool forgiven)
    {
        Vector3 at = AnchorFor(note.type);
        if (forgiven)
        {
            // fever shrugs it off: still say so, but it's not a punishment
            Spawn("<size=70%>MISS</size>\n<size=50%>forgiven!</size>", feverColor, at, 0.8f, 0.7f, 0f);
            return;
        }

        Spawn("MISS", missColor, at, 1.2f, 0.8f, 0.025f);
        Burst(at, missColor, 10, 0.6f);
        Flash(missColor, missFlashAlpha, 0.45f);
        Buzz(missHaptic, missHapticDuration);
        if (missClip != null) uiSource.PlayOneShot(missClip, missVolume);
    }

    void OnComboBroken()
    {
        int lost = score.LastBrokenCombo;
        if (lost < comboLostMinimum) return;
        SpawnInView($"COMBO LOST\n<size=55%>{lost} in a row</size>", missColor, new Vector3(0f, 0.15f, 1.3f), 1.4f, 1.2f, 0.02f);
        Flash(missColor, missFlashAlpha * 1.3f, 0.7f);
        Buzz(missHaptic, missHapticDuration * 2f);
        if (comboLostClip != null) uiSource.PlayOneShot(comboLostClip, comboLostVolume);
    }

    void OnMultiplierRaised(int multiplier)
    {
        bool max = multiplier >= score.MaxMultiplier;
        SpawnInView(max ? $"x{multiplier} MAX!" : $"x{multiplier}!", perfectColor, new Vector3(0f, 0.32f, 1.45f), max ? 1.9f : 1.6f, 1.1f);
        Flash(perfectColor, comboFlashAlpha, 0.5f);
        Buzz(0.35f, 0.08f);
        if (comboUpClip != null) uiSource.PlayOneShot(comboUpClip, comboUpVolume);
    }

    void OnFreeAction(ActionType type, int points)
    {
        Vector3 at = AnchorFor(type);
        Spawn($"+{points}", feverColor, at, 0.6f, 0.5f, 0f);
        Burst(at, feverColor, 8, 0.8f);
    }

    void OnFeverStarted()
    {
        SpawnInView("FEVER TIME!\n<size=55%>x2 points - no misses!</size>", feverColor, new Vector3(0f, 0.25f, 1.35f), 2f, 2f);
        Flash(feverColor, 0.6f, 0.8f);
        Buzz(feverHaptic, 0.3f);
        foreach (Transform a in new[] { chopAnchor, stirAnchor, plateAnchor })
            if (a != null) Burst(a.position + Vector3.up * 0.1f, feverColor, 50, 1.8f);
        if (feverStartClip != null) uiSource.PlayOneShot(feverStartClip, feverStartVolume);
    }

    void OnFeverEnded()
    {
        SpawnInView("Fever over", feverColor, new Vector3(0f, 0.25f, 1.4f), 0.9f, 0.9f);
        if (feverEndClip != null) uiSource.PlayOneShot(feverEndClip, feverEndVolume);
    }

    // ---------- Popups ----------

    Vector3 AnchorFor(ActionType type)
    {
        Transform a = type switch
        {
            ActionType.Stir or ActionType.Flick => stirAnchor,
            ActionType.Plate or ActionType.Flip or ActionType.Smack => plateAnchor,
            _ => chopAnchor,
        };
        return (a != null ? a.position : transform.position) + Vector3.up * popupHeight;
    }

    // a popup at a point in the world
    void Spawn(string message, Color color, Vector3 at, float scale, float life, float shake)
    {
        Popup p = Make(message, color, scale * stationPopupScale, life, shake);
        p.origin = at;
        p.drift = Vector3.up * popupRise;
    }

    // a popup that stays in front of the player's face (x right, y up, z forward from the head, meters)
    void SpawnInView(string message, Color color, Vector3 viewOffset, float scale, float life, float shake = 0f)
    {
        // several at once (a multiplier step and fever on the same hit): the newest goes on top, older ones
        // move down so nothing overlaps
        foreach (Popup other in live)
            if (other.follow) other.viewOffset.y -= 0.075f * scale;
        Popup p = Make(message, color, scale * 1.2f, life, shake);
        p.follow = true;
        p.viewOffset = viewOffset;
        p.drift = Vector3.up * 0.06f;
    }

    Popup Make(string message, Color color, float scale, float life, float shake)
    {
        TextMeshPro text = pool.Count > 0 ? pool.Pop() : CreateText();
        text.gameObject.SetActive(true);
        text.text = message;
        text.color = color;
        text.outlineColor = new Color32(0, 0, 0, 220);
        var p = new Popup { text = text, start = Time.time, life = life, scale = scale * popupSize, shake = shake };
        live.Add(p);
        Place(p, 0f);
        return p;
    }

    TextMeshPro CreateText()
    {
        var go = new GameObject("Judgement popup");
        go.transform.SetParent(transform, false);
        var text = go.AddComponent<TextMeshPro>();
        text.alignment = TextAlignmentOptions.Center;
        text.fontStyle = FontStyles.Bold;
        text.fontSize = 10f; // TMP's world text: font size 10 is about one unit tall
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.rectTransform.sizeDelta = new Vector2(20f, 4f);
        text.outlineWidth = 0.22f;
        text.renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return text;
    }

    void Place(Popup p, float t)
    {
        Transform cam = Head;
        Vector3 pos = p.follow && cam != null
            ? cam.position + FlatRotation(cam) * p.viewOffset
            : p.origin;
        float rise = 1f - (1f - t) * (1f - t);
        pos += p.drift * rise;
        if (p.shake > 0f && cam != null)
            pos += cam.right * (Mathf.Sin(t * 70f) * p.shake * (1f - t));

        // pop in big, settle, shrink away at the end
        float pop = t < 0.15f ? Mathf.Lerp(0.3f, 1.25f, t / 0.15f) : Mathf.Lerp(1.25f, 1f, Mathf.Clamp01((t - 0.15f) / 0.15f));
        if (t > 0.8f) pop *= Mathf.Lerp(1f, 0.7f, (t - 0.8f) / 0.2f);
        p.text.transform.position = pos;
        p.text.transform.localScale = Vector3.one * (0.07f * p.scale * pop);
        if (cam != null) p.text.transform.rotation = Quaternion.LookRotation(pos - cam.position, Vector3.up);
        Color c = p.text.color;
        c.a = t < 0.75f ? 1f : 1f - (t - 0.75f) / 0.25f;
        p.text.color = c;
    }

    // the head's facing, flattened so popups stay upright and level
    static Quaternion FlatRotation(Transform cam)
    {
        Vector3 f = Vector3.ProjectOnPlane(cam.forward, Vector3.up);
        return f.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(f, Vector3.up) : Quaternion.identity;
    }

    Transform Head
    {
        get
        {
            if (head == null && Camera.main != null) head = Camera.main.transform;
            return head;
        }
    }

    // ---------- Sparks ----------

    void BuildSparks()
    {
        var go = new GameObject("Judgement sparks");
        go.transform.SetParent(transform, false);
        sparks = go.AddComponent<ParticleSystem>();
        sparks.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = sparks.main;
        main.playOnAwake = false;
        main.loop = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.7f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.6f, 1.6f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.012f, 0.028f);
        main.gravityModifier = 0.6f;
        main.maxParticles = 600;

        var emission = sparks.emission;
        emission.enabled = true;
        emission.rateOverTime = 0f;

        var shape = sparks.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.03f;

        var size = sparks.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0f));

        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = sparkMaterial;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        if (sparkMaterial == null) renderer.enabled = false;
    }

    void Burst(Vector3 at, Color color, int count, float speed)
    {
        if (sparks == null || sparkMaterial == null) return;
        var emit = new ParticleSystem.EmitParams
        {
            applyShapeToPosition = true,
            position = at,
            startColor = color,
        };
        var main = sparks.main;
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.5f * speed, 1.4f * speed);
        sparks.Emit(emit, count);
    }

    // ---------- Screen-edge flash ----------

    void BuildOverlay()
    {
        if (overlayMaterial == null || Head == null) return;
        var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        go.name = "Judgement overlay";
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(Head, false);
        go.transform.localPosition = new Vector3(0f, 0f, 0.3f);
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = new Vector3(1.4f, 1.2f, 1f); // wider than both eyes' views at this distance
        overlay = go.GetComponent<Renderer>();
        overlay.sharedMaterial = overlayMaterial;
        overlay.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        overlay.receiveShadows = false;
        overlayBlock.SetTexture(BaseMapId, VignetteTexture());
        overlay.enabled = false;
    }

    // clear in the middle, solid toward the edges
    static Texture2D vignette;
    static Texture2D VignetteTexture()
    {
        if (vignette != null) return vignette;
        const int n = 128;
        vignette = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "Vignette" };
        var pixels = new Color32[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                float d = Mathf.Sqrt(dx * dx * 0.8f + dy * dy * 1.1f);
                float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.45f, 1.05f, d));
                pixels[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255));
            }
        vignette.SetPixels32(pixels);
        vignette.Apply();
        return vignette;
    }

    void Flash(Color color, float alpha, float duration)
    {
        flashColor = color;
        flashAlpha = alpha;
        flashTime = Mathf.Max(0.05f, duration);
        flashStart = Time.time;
    }

    void UpdateOverlay()
    {
        if (overlay == null) BuildOverlay();
        if (overlay == null) return;

        // fever: a steady gold glow that throbs on every beat
        bool fever = score != null && score.InFever;
        feverGlow = Mathf.MoveTowards(feverGlow, fever ? 1f : 0f, Time.deltaTime * 3f);
        float feverAlpha = feverGlow * feverGlowAlpha;
        if (feverGlow > 0f && conductor != null && conductor.IsPlaying && conductor.Song != null)
        {
            double beat = conductor.VisualBeat;
            float phase = (float)(beat - System.Math.Floor(beat));
            feverAlpha = feverGlow * (feverGlowAlpha + feverBeatAlpha * (1f - phase) * (1f - phase));
            long whole = (long)System.Math.Floor(beat);
            if (fever && whole != lastFeverBeat)
            {
                lastFeverBeat = whole;
                Buzz(0.12f, 0.03f);
            }
        }

        float t = (Time.time - flashStart) / flashTime;
        float flash = t >= 0f && t < 1f ? flashAlpha * (1f - t) * (1f - t) : 0f;

        float alpha = Mathf.Max(flash, feverAlpha);
        overlay.enabled = alpha > 0.003f;
        if (!overlay.enabled) return;
        Color c = flash >= feverAlpha ? flashColor : feverColor;
        c.a = alpha;
        overlayBlock.SetColor(BaseColorId, c);
        overlay.SetPropertyBlock(overlayBlock);
    }

    // ---------- Haptics ----------

    void Buzz(float amplitude, float duration)
    {
        if (hands == null) return;
        foreach (HapticImpulsePlayer h in hands)
            if (h != null && h.isActiveAndEnabled) h.SendHapticImpulse(amplitude, duration);
    }

    // ---------- Upkeep ----------

    void Update()
    {
        float now = Time.time;
        for (int i = live.Count - 1; i >= 0; i--)
        {
            Popup p = live[i];
            float t = (now - p.start) / p.life;
            if (t >= 1f)
            {
                p.text.gameObject.SetActive(false);
                pool.Push(p.text);
                live.RemoveAt(i);
                continue;
            }
            Place(p, t);
        }
        UpdateOverlay();
    }
}
