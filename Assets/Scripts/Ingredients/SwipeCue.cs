using System.Collections.Generic;
using TMPro;
using UnityEngine;

// Shows the player, on the cutting board itself, which way the next swipe goes:
//   - chevrons laid flat on the board, marching in the swipe direction (faster as the beat gets close)
//   - a big arrow hovering over the back of the board, sliding the same way, with "SWIPE TO PLATE" under it
// It appears once the swipe can be done (its order's chopping is finished) and grows stronger up to its beat,
// flashes and shoots off on a hit, and fades out on a miss. The board's +X axis is "right" (toward the plate).
public class SwipeCue : MonoBehaviour
{
    [SerializeField] Conductor conductor;
    [Tooltip("The cutting board (a box). Its +X axis is 'right'.")]
    [SerializeField] Transform board;
    [SerializeField] ActionStyles styles;
    [Tooltip("Transparent, vertex-colored material with a chevron pointing +U (e.g. Art/UI/BoardChevron).")]
    [SerializeField] Material chevronMaterial;
    [Tooltip("Transparent, vertex-colored material with an arrow pointing +U (e.g. Art/UI/BoardArrow).")]
    [SerializeField] Material arrowMaterial;

    [Header("Timing")]
    [Tooltip("The cue appears this many beats before the swipe is due.")]
    [SerializeField, Min(0.5f)] float leadBeats = 1.5f;
    [Tooltip("Brightness while the order still has steps to do before the swipe (0 = hidden until the chopping is done).")]
    [SerializeField, Range(0f, 1f)] float waitingIntensity = 0f;
    [Tooltip("Strongest the cue gets, right on the swipe's beat (0-1).")]
    [SerializeField, Range(0f, 1f)] float maxIntensity = 0.75f;
    [SerializeField, Min(0.1f)] float fadeSpeed = 6f;

    [Header("Chevrons on the board")]
    [SerializeField, Min(1)] int chevronCount = 3;
    [SerializeField, Min(0.01f)] float chevronLength = 0.08f; // along the board
    [SerializeField, Min(0.01f)] float chevronWidth = 0.14f;  // across the board
    [SerializeField] float slowSpeed = 0.25f; // m/s, far from the beat
    [SerializeField] float fastSpeed = 0.7f;  // m/s, on the beat
    [SerializeField, Min(0f)] float surfaceLift = 0.004f;

    [Header("Floating arrow (kept low so it never blocks the view of the ticket rail)")]
    [SerializeField, Min(0.01f)] float arrowSize = 0.13f;
    [SerializeField] float arrowHeight = 0.07f;  // above the board top
    [SerializeField] float arrowBack = 0.04f;    // toward the far edge of the board
    [SerializeField] float arrowTravel = 0.26f;  // how far it slides each loop
    [Tooltip("Degrees the arrow (and label) lean back from upright, so they face up at the player.")]
    [SerializeField] float arrowTilt = 55f;
    [SerializeField] float labelSize = 0.4f;

    [Header("Hit flash")]
    [SerializeField] Color hitColor = new(1f, 0.85f, 0.3f, 1f);
    [SerializeField, Min(0.05f)] float hitTime = 0.4f;

    Mesh chevronMesh, arrowMesh;
    MeshRenderer chevronRenderer, arrowRenderer;
    TextMeshPro label;
    Transform root;
    readonly List<Vector3> verts = new();
    readonly List<Color> colors = new();
    readonly List<Vector2> uvs = new();
    readonly List<int> tris = new();

    Note current;
    float intensity;     // 0..1 how visible the cue is
    float dirSign = 1f;  // +1 right, -1 left
    Color baseColor = new(1f, 0.6f, 0.1f);
    float flashStart = -10f;
    float phase;         // chevron march, meters
    float arrowPhase;    // 0..1 arrow slide loop

    void Awake()
    {
        if (board == null) { enabled = false; return; }

        // not under the board itself: it's non-uniformly scaled
        root = new GameObject("Swipe cue").transform;
        root.SetParent(board.parent, false);

        chevronMesh = NewMesh("Chevrons", chevronMaterial, out chevronRenderer);
        arrowMesh = NewMesh("Arrow", arrowMaterial, out arrowRenderer);

        var labelGo = new GameObject("Label");
        labelGo.transform.SetParent(root, false);
        label = labelGo.AddComponent<TextMeshPro>();
        label.alignment = TextAlignmentOptions.Center;
        label.fontSize = labelSize;
        label.fontStyle = FontStyles.Bold;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.outlineWidth = 0.25f;
        label.outlineColor = new Color32(30, 20, 10, 255);
        label.rectTransform.sizeDelta = new Vector2(0.6f, 0.1f);
        label.text = "";

        SetVisible(false);
    }

    Mesh NewMesh(string name, Material material, out MeshRenderer renderer)
    {
        var go = new GameObject(name);
        go.transform.SetParent(root, false);
        var mesh = new Mesh { name = name };
        mesh.MarkDynamic();
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return mesh;
    }

    void OnEnable()
    {
        if (conductor == null) return;
        conductor.NoteHit += OnHit;
        conductor.NoteMissed += OnMissed;
        conductor.SongStarted += OnSongStarted;
    }

    void OnDisable()
    {
        if (conductor == null) return;
        conductor.NoteHit -= OnHit;
        conductor.NoteMissed -= OnMissed;
        conductor.SongStarted -= OnSongStarted;
    }

    void OnSongStarted()
    {
        current = null;
        intensity = 0f;
        flashStart = -10f;
    }

    void OnHit(Note note, double delta)
    {
        if (!note.IsSwipe) return;
        flashStart = Time.time;
        dirSign = note.direction == SwipeDirection.Left ? -1f : 1f;
        if (note == current) current = null;
    }

    void OnMissed(Note note)
    {
        if (note == current) current = null;
    }

    void LateUpdate()
    {
        if (board == null) return;
        float dt = Time.deltaTime;
        double spb = conductor != null && conductor.Song != null ? conductor.Song.SecondsPerBeat : 0.5;

        // look well ahead: a swipe can be done as soon as its order's chopping is finished
        Note next = conductor != null ? conductor.PeekNext(n => n.IsSwipe, 16 * spb) : null;
        if (next != null && next != current)
        {
            current = next;
            dirSign = next.direction == SwipeDirection.Left ? -1f : 1f;
            if (styles != null)
            {
                ActionStyles.Entry style = styles.Get(next.type);
                baseColor = style.color;
                string hint = style.Hint(next.direction);
                label.text = string.IsNullOrEmpty(hint)
                    ? $"SWIPE {ActionStyles.Arrow(next.direction)}"
                    : dirSign < 0f ? $"{ActionStyles.Arrow(next.direction)} {hint.ToUpperInvariant()}"
                                   : $"{hint.ToUpperInvariant()} {ActionStyles.Arrow(next.direction)}";
            }
        }
        if (next == null) current = null;

        // how close the beat is (0 far .. 1 due); dimmed until the order's earlier steps are done
        float closeness = 0f, target = 0f;
        if (current != null)
        {
            double beatsLeft = (current.time - conductor.VisualTime) / spb;
            closeness = 1f - Mathf.Clamp01((float)(beatsLeft / leadBeats));
            // fades in over the lead, so it reads as "coming up" and is strongest right on the beat
            // shown whenever the swipe can be done (the chopping is finished), strongest from its beat on
            bool inLead = beatsLeft <= leadBeats;
            target = conductor.CanSwipeNow(current) ? maxIntensity * Mathf.Lerp(0.5f, 1f, closeness)
                   : inLead ? waitingIntensity : 0f;
        }

        float flash = 1f - Mathf.Clamp01((Time.time - flashStart) / hitTime);
        intensity = Mathf.MoveTowards(intensity, target, dt * fadeSpeed);
        float shown = Mathf.Max(intensity, flash);
        if (shown <= 0.001f)
        {
            SetVisible(false);
            return;
        }
        SetVisible(true);

        // board frame: top centre, unscaled axes
        Vector3 top = board.position + board.up * (board.lossyScale.y * 0.5f);
        root.SetPositionAndRotation(top, board.rotation);
        Vector2 half = new(board.lossyScale.x * 0.5f, board.lossyScale.z * 0.5f);

        // a hit shoots everything off quickly in the swipe direction
        float speed = Mathf.Lerp(slowSpeed, fastSpeed, closeness * closeness) + flash * 2.5f;
        phase += speed * dt;
        arrowPhase += dt * Mathf.Lerp(0.8f, 1.8f, closeness) + flash * dt * 3f;

        // the beat pulse: brighter for a moment on every beat once it's close
        float beatPulse = 0f;
        if (conductor != null && conductor.IsPlaying)
        {
            double b = conductor.VisualTime / spb;
            beatPulse = Mathf.Pow(1f - (float)(b - System.Math.Floor(b)), 6f) * closeness;
        }

        Color c = Color.Lerp(Color.Lerp(baseColor, Color.white, 0.35f * beatPulse), hitColor, flash);
        // vertex colors skip the sRGB->linear conversion material colors get, so do it here or they wash out
        if (QualitySettings.activeColorSpace == ColorSpace.Linear) c = c.linear;
        float alpha = Mathf.Clamp01(shown);

        BuildChevrons(half, c, alpha);
        BuildArrow(half, c, alpha * (flash > 0f ? flash : 1f), flash);

        label.color = new Color(1f, 1f, 1f, alpha * (1f - flash));
        label.transform.localPosition = new Vector3(0f, 0.03f, half.y + 0.05f); // just behind the board's far edge
        label.transform.localRotation = Quaternion.Euler(arrowTilt, 0f, 0f);
    }

    void BuildChevrons(Vector2 half, Color color, float alpha)
    {
        verts.Clear(); colors.Clear(); uvs.Clear(); tris.Clear();
        float length = half.x * 2f;
        float spacing = length / chevronCount;
        float hw = Mathf.Min(chevronWidth, half.y * 2f) * 0.5f;
        float hl = chevronLength * 0.5f;

        for (int i = 0; i < chevronCount; i++)
        {
            // position along the board in the swipe direction, wrapping around
            float s = Mathf.Repeat(i * spacing + phase, length);     // 0..length, in the travel direction
            float x = (-half.x + s) * dirSign;
            float edge = Mathf.Min(s, length - s) / (spacing * 0.9f); // fade in/out at the ends
            float a = alpha * Mathf.Clamp01(edge) * Mathf.Lerp(0.7f, 1f, s / length); // stronger toward where it's going
            AddQuad(new Vector3(x, surfaceLift, 0f), Vector3.right * hl, Vector3.forward * hw,
                    new Color(color.r, color.g, color.b, a), dirSign < 0f);
        }
        Apply(chevronMesh);
    }

    void BuildArrow(Vector2 half, Color color, float alpha, float flash)
    {
        verts.Clear(); colors.Clear(); uvs.Clear(); tris.Clear();
        // slides from behind the middle to past it, fading in and out, on a loop
        float t = Mathf.Repeat(arrowPhase, 1f);
        float x = (t - 0.5f) * arrowTravel * dirSign;
        float a = alpha * Mathf.Lerp(0.35f, 1f, Mathf.Sin(t * Mathf.PI)); // never fully gone, so it always reads
        float size = arrowSize * (1f + 0.3f * flash);

        Quaternion tilt = Quaternion.Euler(arrowTilt, 0f, 0f);
        Vector3 center = new(x, arrowHeight, arrowBack);
        AddQuad(center, Vector3.right * size * 0.5f, tilt * Vector3.up * size * 0.5f,
                new Color(color.r, color.g, color.b, a), dirSign < 0f);
        Apply(arrowMesh);
    }

    // a quad centred at c spanning ±u (texture U, the "pointing" axis) and ±v; flip mirrors it to point -U
    void AddQuad(Vector3 c, Vector3 u, Vector3 v, Color color, bool flip)
    {
        int i = verts.Count;
        verts.Add(c - u - v); verts.Add(c + u - v); verts.Add(c + u + v); verts.Add(c - u + v);
        float u0 = flip ? 1f : 0f, u1 = flip ? 0f : 1f;
        uvs.Add(new Vector2(u0, 0f)); uvs.Add(new Vector2(u1, 0f)); uvs.Add(new Vector2(u1, 1f)); uvs.Add(new Vector2(u0, 1f));
        for (int k = 0; k < 4; k++) colors.Add(color);
        tris.Add(i); tris.Add(i + 2); tris.Add(i + 1);
        tris.Add(i); tris.Add(i + 3); tris.Add(i + 2);
    }

    void Apply(Mesh mesh)
    {
        mesh.Clear();
        mesh.SetVertices(verts);
        mesh.SetColors(colors);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
    }

    void SetVisible(bool visible)
    {
        if (chevronRenderer.enabled == visible) return;
        chevronRenderer.enabled = visible;
        arrowRenderer.enabled = visible;
        label.gameObject.SetActive(visible); // the whole object, so TMP's renderers can't linger
    }

    void OnDestroy()
    {
        if (chevronMesh) Destroy(chevronMesh);
        if (arrowMesh) Destroy(arrowMesh);
        if (root) Destroy(root.gameObject);
    }
}
