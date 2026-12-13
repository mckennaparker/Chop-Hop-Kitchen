using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

// The knife's sharp edge. Cuts two kinds of things:
//   SliceableIngredient (a cucumber, an apple...): chopping down into it from above, anywhere along it, slices it
//     exactly there once the edge is deep enough. One chop per stroke: lift the edge back up to chop again.
//   Cuttable (the old spheres, still used by some test scenes): cut by sweeping the edge through them.
// Each cut is a Chop action for the Conductor, which judges its timing.
public class Blade : MonoBehaviour
{
    [Tooltip("The two ends of the sharp edge")]
    [SerializeField] Transform edgeBase;
    [SerializeField] Transform edgeTip;
    [SerializeField] Conductor conductor;
    [SerializeField, Range(1, 8)] int substeps = 4;

    [Tooltip("Cut completes when the edge is within this distance (meters) of the far surface")]
    [SerializeField] float completionMargin = 0.01f;

    [Header("Slicing ingredients")]
    [Tooltip("The chop completes when the edge is this deep (0 = the ingredient's middle, 1 = its top, -1 = its bottom).")]
    [SerializeField, Range(-1f, 1f)] float chopDepth = 0.1f;
    [Tooltip("A chop has to come in from above: the edge must first touch the ingredient higher than this (same scale).")]
    [SerializeField, Range(-1f, 1f)] float entryHeight = 0.3f;
    [Tooltip("After a chop, lifting the edge back up to this height (same scale) readies the next chop, without having to lift it clear of the ingredient.")]
    [SerializeField, Range(-1f, 1.2f)] float rearmHeight = 0.5f;
    [Tooltip("A chop has to be coming DOWN: the edge's downward speed must be at least this many times its sideways speed when it lands. Keeps a sweep across the board (a swipe) from chopping the pieces it passes over.")]
    [SerializeField, Min(0f)] float chopSteepness = 0.7f;
    [Tooltip("...and this many times while a swipe is due and no chop is: then the knife is almost certainly sweeping.")]
    [SerializeField, Min(0f)] float swipeTimeSteepness = 1.5f;
    [Tooltip("Log each chop and why one didn't count (diagnostics).")]
    [SerializeField] bool showDebugLogs;
    [Tooltip("While the edge is within this height (meters) above an ingredient, the guide line nearest to it lights up: the one a cut there uses up.")]
    [SerializeField, Min(0f)] float highlightHeight = 0.2f;

    [Header("Haptics")]
    [SerializeField] bool haptics = true;
    [Tooltip("Light tick when the edge starts cutting into something.")]
    [SerializeField, Range(0f, 1f)] float cutStartAmplitude = 0.15f;
    [SerializeField, Min(0f)] float cutStartDuration = 0.03f;
    [Tooltip("Solid thunk when a chop completes.")]
    [SerializeField, Range(0f, 1f)] float chopAmplitude = 0.7f;
    [SerializeField, Min(0f)] float chopDuration = 0.08f;

    XRGrabInteractable grab;
    Vector3 prevA, prevB;
    Vector3 edgeVelocity; // the edge's middle, smoothed (world, m/s)

    public Transform EdgeBase => edgeBase;
    public float LastChopTime { get; private set; } = -10f; // Time.time of the last chop (sliced or not)
    public Transform EdgeTip => edgeTip;
    bool hasPrev;

    void Awake() => grab = GetComponentInParent<XRGrabInteractable>();

    void OnEnable() => hasPrev = false;   // avoid a fake sweep from stale positions

    void OnDisable()
    {
        foreach (var c in Cuttable.All) CancelCut(c);
    }

    void LateUpdate()
    {
        Vector3 a = edgeBase.position, b = edgeTip.position;

        if (!hasPrev)
        {
            prevA = a; prevB = b; hasPrev = true;
            return;
        }

        float dt = Mathf.Max(Time.deltaTime, 1e-4f);
        edgeVelocity = Vector3.Lerp(edgeVelocity, ((a + b) - (prevA + prevB)) * 0.5f / dt, 0.6f);

        bool held = grab != null && grab.isSelected;
        UpdateSlicing(a, b, held);
        var all = Cuttable.All;

        for (int k = all.Count - 1; k >= 0; k--)
        {
            if (k >= all.Count) continue;          // list can change if a callback disables something
            var c = all[k];
            if (c == null || c.IsCut || c.Sphere == null) continue;

            if (!held) { CancelCut(c); continue; }

            for (int i = 1; i <= substeps; i++)
            {
                float t0 = (i - 1) / (float)substeps, t1 = i / (float)substeps;
                Vector3 a0 = Vector3.Lerp(prevA, a, t0), b0 = Vector3.Lerp(prevB, b, t0);
                Vector3 a1 = Vector3.Lerp(prevA, a, t1), b1 = Vector3.Lerp(prevB, b, t1);
                Vector3 motion = (a1 + b1) * 0.5f - (a0 + b0) * 0.5f;

                if (Step(c, a1, b1, motion)) break;   // true = cut completed
            }

            // Apply the color once per frame instead of once per substep
            if (c.bladeActive && !c.IsCut) c.SetProgress(c.bladeProgress);
        }

        prevA = a;
        prevB = b;
    }

    // Returns true if this step completed the cut
    bool Step(Cuttable c, Vector3 a, Vector3 b, Vector3 motion)
    {
        GetSphere(c.Sphere, out Vector3 center, out float r);

        Vector3 p = ClosestOnSegment(a, b, center);   // point on the edge nearest the center
        Vector3 w = p - center;
        bool touching = w.sqrMagnitude <= r * r;
        bool justEntered = touching && !c.bladeTouching;
        c.bladeTouching = touching;

        Vector3 u = (b - a).normalized;

        // --- Begin: the edge touches the sphere while moving ---
        if (!c.bladeActive)
        {
            if (!touching) return false;

            Vector3 m = motion - u * Vector3.Dot(motion, u);   // sweep direction, minus sliding along the edge
            if (m.sqrMagnitude < 1e-10f) return false;
            Vector3 dir = m.normalized;

            // Fresh contact always starts a cut, even if a fast swing is already past the center.
            // Contact that began some other way must be heading inward.
            if (!justEntered && Vector3.Dot(w, dir) > 0f) return false;

            c.bladeSweep = dir;
            c.bladeActive = true;
            Pulse(cutStartAmplitude, cutStartDuration);
            // fall through and evaluate this same step
        }

        // --- Cutting ---
        Vector3 n = c.bladeSweep;
        float s = Vector3.Dot(w, n);                       // position along the sweep, 0 = center
        float q2 = w.sqrMagnitude - s * s;
        float e = Mathf.Sqrt(Mathf.Max(0f, r * r - q2));   // far surface at +e, near surface at -e

        if (s > 0f && e - s <= completionMargin)
        {
            Complete(c, p, u);
            return true;
        }

        if (!touching)
        {
            if (s > 0f) { Complete(c, p, u); return true; }
            CancelCut(c);
            return false;
        }

        c.bladeProgress = e > 1e-4f ? Mathf.Clamp01((s + e) / (2f * e)) : 1f;
        return false;
    }

    // ---------- Slicing ingredients ----------

    bool insideIngredient; // the edge is in an ingredient (any)
    bool chopArmed;        // ...and came in from above: going deep enough is a chop
    bool wasAbove;         // last sample the edge was over an ingredient, above it (a fast chop can skip the entry height)

    struct Contact
    {
        public bool inside;           // the edge is within the ingredient here
        public bool above;            // ...or not, but right over one (within Highlight Height above it)
        public float depth;           // edge height relative to the ingredient's axis, in radii (1 = top)
        public SliceableIngredient ingredient;
        public SlicePiece piece;      // where the edge is
        public float x;               // ...and where along the piece's axis (local)
    }

    void UpdateSlicing(Vector3 a, Vector3 b, bool held)
    {
        var all = SliceableIngredient.All;
        if (all.Count == 0) return;

        if (!held)
        {
            insideIngredient = chopArmed = wasAbove = false;
            foreach (var ing in all) ing.Highlight(null);
            return;
        }

        // light up the guide line a cut here would use up
        Contact now = Probe(a, b, true);

        for (int i = 1; i <= substeps; i++)
        {
            float t = i / (float)substeps;
            Contact c = i == substeps ? now : Probe(Vector3.Lerp(prevA, a, t), Vector3.Lerp(prevB, b, t), false);

            if (!c.inside)
            {
                insideIngredient = chopArmed = false; // out: the next chop can start
                wasAbove = c.above;
                continue;
            }
            if (!insideIngredient)
            {
                insideIngredient = true;
                // came in from above (not sliding in from the side): high enough, or right over it a moment ago
                // (a fast chop can be deep by its first sample inside)
                chopArmed = c.depth >= entryHeight || wasAbove;
                wasAbove = false;
                if (chopArmed) Pulse(cutStartAmplitude, cutStartDuration);
                else if (showDebugLogs) Debug.Log($"[Chop] {Stamp} edge entered the {c.ingredient.Type.name} low (at {c.depth:F2} of its radius, needs {entryHeight:F2} or higher): from the side, not a chop", this);
            }
            else if (!chopArmed && c.depth >= rearmHeight)
            {
                chopArmed = true; // lifted back up inside it: ready for the next chop
                Pulse(cutStartAmplitude, cutStartDuration);
            }
            if (chopArmed && c.depth <= chopDepth)
            {
                chopArmed = false; // one chop per stroke, cut exactly where it lands: guides are only a suggestion
                if (!ComingDown(c)) break;
                LastChopTime = Time.time;
                bool sliced = c.ingredient.CutAt(c.piece, c.x);
                Pulse(sliced ? chopAmplitude : cutStartAmplitude, chopDuration);
                bool hit = conductor != null && conductor.RegisterAction(ActionType.Chop);
                if (showDebugLogs)
                    Debug.Log($"[Chop] {Stamp} chop on the {c.ingredient.Type.name}: {(sliced ? "sliced" : "nothing to slice there (a piece's end)")}, {(hit ? "hit a note" : "NO NOTE in its window")}", this);
                break;
            }
        }
    }

    // a chop is the knife coming down onto the ingredient; the edge sliding across it (sweeping the pieces off
    // the board) isn't, even if it dips in from above
    bool ComingDown(Contact c)
    {
        float down = -edgeVelocity.y;
        float sideways = new Vector2(edgeVelocity.x, edgeVelocity.z).magnitude;
        bool swipeTime = conductor != null && conductor.IsPlaying && conductor.DueSwipe() != null
                      && conductor.DueNote(ActionType.Chop) == null;
        float steepness = swipeTime ? swipeTimeSteepness : chopSteepness;
        if (down >= steepness * sideways) return true;
        if (showDebugLogs)
            Debug.Log($"[Chop] {Stamp} edge went through the {c.ingredient.Type.name} sideways ({sideways:F2} m/s across, {down:F2} m/s down, needs {steepness:F1}x{(swipeTime ? " while a swipe is due" : "")}): a sweep, not a chop", this);
        return false;
    }

    string Stamp => conductor != null ? $"song {conductor.SongTime:F2}s, frame {Time.unscaledDeltaTime * 1000f:F0}ms," : "";

    // where the edge segment a-b is relative to the ingredients' pieces: the deepest piece it's in. With
    // `highlight`, also lights up the guide line nearest to where the edge is over an ingredient.
    Contact Probe(Vector3 a, Vector3 b, bool highlight)
    {
        Contact best = default;
        best.depth = float.MaxValue;
        SliceableIngredient litOwner = null;
        Vector3 litAt = default;
        float litHeight = float.MaxValue;
        Vector3 up = Vector3.up;

        var all = SliceableIngredient.All;
        for (int k = 0; k < all.Count; k++)
        {
            SliceableIngredient ing = all[k];
            if (ing.Taken) continue;
            IngredientType type = ing.Type;
            var pieces = ing.Pieces;
            for (int j = 0; j < pieces.Count; j++)
            {
                SlicePiece piece = pieces[j];
                if (piece == null) continue;
                Transform t = piece.transform;
                float scale = t.lossyScale.x;
                Vector3 p0 = t.TransformPoint(new Vector3(piece.X0, 0f, 0f));
                Vector3 p1 = t.TransformPoint(new Vector3(piece.X1, 0f, 0f));
                ClosestBetweenSegments(a, b, p0, p1, out Vector3 onEdge, out Vector3 onAxis, out float axisT);

                float x = Mathf.Lerp(piece.X0, piece.X1, axisT);         // local position along the axis
                float r = Mathf.Max(type.RadiusAt(x), type.radius * 0.35f) * scale;
                Vector3 v = onEdge - onAxis;
                float h = Vector3.Dot(v, up);
                float lateral = (v - up * h).magnitude;
                bool over = lateral <= r * 1.2f;

                if (highlight && over && h <= r + highlightHeight && h >= -r && h < litHeight)
                {
                    litOwner = ing; litAt = onAxis; litHeight = h;
                }

                bool inside = over && h <= r * 1.05f && h >= -r * 1.6f;
                if (!inside)
                {
                    if (over && h > r && h <= r + highlightHeight) best.above = true;
                    continue;
                }
                float depth = h / r;
                if (!best.inside || depth < best.depth)
                {
                    best.inside = true;
                    best.depth = depth;
                    best.ingredient = ing;
                    best.piece = piece;
                    best.x = x;
                }
            }
        }

        if (highlight)
            for (int k = 0; k < all.Count; k++)
                all[k].Highlight(all[k] == litOwner ? all[k].NearestLine(litAt) : null);
        return best;
    }

    // closest points between segments p1-q1 and p2-q2 (t = fraction along the second)
    static void ClosestBetweenSegments(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2, out Vector3 c1, out Vector3 c2, out float t)
    {
        Vector3 d1 = q1 - p1, d2 = q2 - p2, r = p1 - p2;
        float a = Vector3.Dot(d1, d1), e = Vector3.Dot(d2, d2), f = Vector3.Dot(d2, r);
        float s;
        if (a <= 1e-9f && e <= 1e-9f) { s = t = 0f; }
        else if (a <= 1e-9f) { s = 0f; t = Mathf.Clamp01(f / e); }
        else
        {
            float c = Vector3.Dot(d1, r);
            if (e <= 1e-9f) { t = 0f; s = Mathf.Clamp01(-c / a); }
            else
            {
                float b = Vector3.Dot(d1, d2), denom = a * e - b * b;
                s = denom > 1e-9f ? Mathf.Clamp01((b * f - c * e) / denom) : 0f;
                t = (b * s + f) / e;
                if (t < 0f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                else if (t > 1f) { t = 1f; s = Mathf.Clamp01((b - c) / a); }
            }
        }
        c1 = p1 + d1 * s;
        c2 = p2 + d2 * t;
    }

    void Complete(Cuttable c, Vector3 edgePoint, Vector3 edgeDir)
    {
        Vector3 normal = Vector3.Cross(edgeDir, c.bladeSweep).normalized;
        c.Cut(edgePoint, normal);     // Cut() clears the blade state itself
        LastChopTime = Time.time;
        Pulse(chopAmplitude, chopDuration);
        if (conductor != null) conductor.RegisterAction(ActionType.Chop);
    }

    void Pulse(float amplitude, float duration)
    {
        if (haptics && grab != null && grab.isSelected) GrabHaptics.Send(grab, amplitude, duration);
    }

    static void CancelCut(Cuttable c)
    {
        if (c == null) return;
        if (c.bladeActive)
        {
            c.bladeActive = false;
            c.ResetProgress();
        }
        c.bladeTouching = false;
    }

    static Vector3 ClosestOnSegment(Vector3 a, Vector3 b, Vector3 p)
    {
        Vector3 ab = b - a;
        float len2 = ab.sqrMagnitude;
        if (len2 < 1e-10f) return a;
        return a + ab * Mathf.Clamp01(Vector3.Dot(p - a, ab) / len2);
    }

    static void GetSphere(SphereCollider sc, out Vector3 center, out float radius)
    {
        center = sc.transform.TransformPoint(sc.center);
        Vector3 s = sc.transform.lossyScale;
        radius = sc.radius * Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
    }
}