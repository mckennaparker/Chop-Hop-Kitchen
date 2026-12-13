using System.Collections.Generic;
using UnityEngine;

// A whole ingredient on the cutting board (a cucumber, an apple...) that the knife slices up.
//
// It can be sliced anywhere (Blade decides where the knife came down): the piece there splits in two exactly
// there (AxisSlicer). When it's time to chop, every piece glows white (SetGlow, driven by the CuttingStation).
// Optional evenly spaced guide rings (Settings.showGuideLines, off by default) are only a suggestion: each cut
// removes the guide line nearest to it.
// Pieces keep the ingredient's local frame (the axis is local X), so the remaining lines stay put on them even
// as they move. After its first cut the pieces are physics bodies: they fall apart a little and settle on the
// board. A chop swipe takes every piece (cut or not) off the board: TakePieces.
//
// Built at runtime by the CuttingStation (Build); the root itself has no mesh, its pieces are children.
public class SliceableIngredient : MonoBehaviour
{
    public class Line
    {
        public SlicePiece piece; // the piece the line is on (changes as the ingredient is cut)
        public float x;          // local position along the axis
        public LineRenderer ring;
    }

    public static readonly List<SliceableIngredient> All = new();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => All.Clear();

    public IngredientType Type { get; private set; }
    public IReadOnlyList<SlicePiece> Pieces => pieces;
    public IReadOnlyList<Line> Lines => lines; // lines still to be cut
    public int CutCount { get; private set; }
    public bool Taken { get; private set; }    // swiped off the board

    readonly List<SlicePiece> pieces = new();
    readonly List<Line> lines = new();
    Settings settings;
    Color lineColor;
    Line highlighted;
    float pulse = 1f;


    [System.Serializable]
    public class Settings
    {
        [Tooltip("Material for the outside (URP Lit; colored per ingredient).")]
        public Material skinMaterial;
        [Tooltip("Material for the cut faces (URP Lit; colored per ingredient).")]
        public Material fleshMaterial;
        [Tooltip("Draw the evenly spaced guide rings. Off: no rings; the ingredient glows (Glow Material) when it's time to chop, and can be cut anywhere.")]
        public bool showGuideLines = false;
        [Tooltip("Additive glow shell drawn over the pieces when a chop is coming (e.g. Art/Chop/IngredientGlow).")]
        public Material glowMaterial;
        [Tooltip("Vertex-colored, transparent material for the cut lines (e.g. Art/Swipe/SwipeTrail).")]
        public Material lineMaterial;
        [Min(0.0005f)] public float lineWidth = 0.005f;
        [Min(0.0005f)] public float highlightWidth = 0.009f;
        [Tooltip("Rings sit this far outside the surface (meters), the same on every ingredient.")]
        [Min(0f)] public float lineGap = 0.003f;
        [Tooltip("Guide lines are at least this far apart (meters): an ingredient gets only as many cuts as fit.")]
        [Min(0.005f)] public float minCutSpacing = 0.035f;
        public string pieceLayer = "Fragment";
        [Min(0.01f)] public float pieceMass = 0.2f;
        [Tooltip("m/s pushing the two sides of a cut apart (the smaller side, the slice coming off, gets most of it).")]
        [Min(0f)] public float separationSpeed = 0.45f;
        [Tooltip("m/s upward kick on the slice coming off, so it visibly hops away.")]
        [Min(0f)] public float cutPop = 0.25f;
        [Tooltip("rad/s the slice coming off tips outward with, so it falls away from the rest.")]
        [Min(0f)] public float sliceTip = 7f;
        [Tooltip("Friction for the pieces, so slices don't skate or roll off the board.")]
        public PhysicsMaterial pieceMaterial;
    }

    void OnEnable() => All.Add(this);
    void OnDisable() => All.Remove(this);

    // ---------- Building ----------

    public static SliceableIngredient Create(IngredientType type, int cuts, Color lineColor, Settings settings, Transform parent)
    {
        var go = new GameObject($"Ingredient ({type.name})");
        go.transform.SetParent(parent, false);
        var ingredient = go.AddComponent<SliceableIngredient>();
        ingredient.Build(type, cuts, lineColor, settings);
        return ingredient;
    }

    void Build(IngredientType type, int cuts, Color color, Settings s)
    {
        Type = type;
        settings = s;
        lineColor = color;
        cuts = Mathf.Min(cuts, type.CutsThatFit(s.minCutSpacing));

        SlicePiece whole = NewPiece(type.Mesh, false, -type.HalfLength, type.HalfLength, false, false);
        whole.transform.localPosition = Vector3.zero;
        whole.transform.localRotation = Quaternion.identity;
        whole.Body.isKinematic = true; // sits still until it's first cut

        for (int i = 0; i < cuts; i++)
        {
            var line = new Line { piece = whole, x = type.CutX(i, cuts) };
            if (s.showGuideLines) line.ring = MakeRing(whole.transform, line.x);
            lines.Add(line);
        }
        UpdateLines();
    }

    SlicePiece NewPiece(Mesh mesh, bool ownsMesh, float x0, float x1, bool cutLow, bool cutHigh)
    {
        var go = new GameObject($"{Type.name} piece");
        int layer = LayerMask.NameToLayer(settings.pieceLayer);
        go.layer = layer >= 0 ? layer : gameObject.layer;
        go.transform.SetParent(transform, false);

        var piece = go.AddComponent<SlicePiece>();
        piece.Setup(this, mesh, ownsMesh, x0, x1, cutLow, cutHigh, settings, Type);
        pieces.Add(piece);
        return piece;
    }

    LineRenderer MakeRing(Transform piece, float x)
    {
        var go = new GameObject("Cut line");
        go.transform.SetParent(piece, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = false;
        lr.loop = true;
        lr.sharedMaterial = settings.lineMaterial;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.numCornerVertices = 0;
        lr.alignment = LineAlignment.View;

        const int n = 28;
        float r = Type.RadiusAt(x) + settings.lineGap;
        lr.positionCount = n;
        for (int i = 0; i < n; i++)
        {
            float a = i / (float)n * Mathf.PI * 2f;
            lr.SetPosition(i, new Vector3(x, Mathf.Cos(a) * r, Mathf.Sin(a) * r));
        }
        return lr;
    }

    // ---------- Cut lines ----------

    // the line the blade is lined up with (brighter, thicker); null for none
    public void Highlight(Line line)
    {
        if (highlighted == line) return;
        highlighted = line;
        UpdateLines();
    }

    // 0..1 brightness pulse (e.g. on the beat)
    public void SetPulse(float value)
    {
        if (Mathf.Abs(value - pulse) < 0.01f) return;
        pulse = value;
        UpdateLines();
    }

    void UpdateLines()
    {
        foreach (Line l in lines)
        {
            if (l.ring == null) continue;
            bool hot = l == highlighted;
            Color c = hot ? Color.Lerp(lineColor, Color.white, 0.6f) : lineColor;
            c.a = hot ? 1f : Mathf.Lerp(0.55f, 1f, pulse);
            l.ring.startColor = l.ring.endColor = c;
            l.ring.widthMultiplier = hot ? settings.highlightWidth : settings.lineWidth;
        }
    }

    // ---------- Glow ----------

    public float Glow { get; private set; }

    // lights every piece up in white (0 = off .. 1 = full): it's time to chop
    public void SetGlow(float amount)
    {
        Glow = amount;
        foreach (SlicePiece p in pieces) if (p != null) p.SetGlow(amount);
    }

    // ---------- Slicing ----------

    // a piece thinner than this (meters) can't be made: a cut right at a piece's end doesn't slice anything
    const float MinPieceLength = 0.003f;

    // slices the ingredient at this guide line. Returns false if it's not one of its lines.
    public bool Cut(Line line)
    {
        if (line == null || !lines.Contains(line) || line.piece == null) return false;
        return CutAt(line.piece, line.x);
    }

    // slices `piece` (one of this ingredient's) exactly at local position x along its axis, and removes the guide
    // line nearest to the cut. Returns false if there's nothing to cut there (right at the piece's end).
    public bool CutAt(SlicePiece piece, float x)
    {
        if (piece == null || piece.Owner != this || Taken) return false;
        if (x - piece.X0 < MinPieceLength || piece.X1 - x < MinPieceLength) return false;

        // cut across the axis at x (piece = mesh space), nudged off any ring of vertices so no sliver triangles
        float cutX = ClearOfVertices(piece.Mesh, x);
        if (!AxisSlicer.Slice(piece.Mesh, cutX, out Mesh lowMesh, out Mesh highMesh)) return false;

        CutCount++;
        RemoveLine(NearestLine(piece.transform.TransformPoint(new Vector3(x, 0f, 0f))));

        bool firstCut = CutCount == 1;
        Physics.SyncTransforms(); // the bodies must match where things are now (e.g. moved this frame) before they go dynamic

        // the high side (+X) becomes a new piece; this piece keeps the low side
        SlicePiece high = NewPiece(highMesh, true, x, piece.X1, true, piece.CutHigh);
        high.transform.SetPositionAndRotation(piece.transform.position, piece.transform.rotation);
        high.transform.localScale = piece.transform.localScale;
        piece.Reshape(lowMesh, true, piece.X0, x, piece.CutLow, true);

        foreach (Line l in lines)
        {
            if (l.piece != piece || l.x <= x) continue;
            l.piece = high;
            if (l.ring != null) l.ring.transform.SetParent(high.transform, false);
        }
        UpdateLines();

        // after the first cut the whole ingredient comes alive; then the two sides push apart a little
        if (firstCut) foreach (SlicePiece p in pieces) p.MakeDynamic(Vector3.zero);
        // the two sides come apart so the cut reads clearly: the smaller one (the slice) hops off and tips away
        // from the rest, the bigger one is only nudged back
        Vector3 axis = piece.transform.TransformDirection(Vector3.right);
        Vector3 inherited = piece.Body.isKinematic ? Vector3.zero : piece.Body.linearVelocity;
        float lowLength = x - piece.X0, highLength = high.X1 - x;
        float lowShare = Mathf.Clamp(highLength / (lowLength + highLength), 0.2f, 0.8f); // shorter side moves more
        bool lowIsSlice = lowLength < highLength;
        SlicePiece slice = lowIsSlice ? piece : high;
        Vector3 outward = lowIsSlice ? -axis : axis; // the way the slice goes

        Vector3 up = Vector3.up * settings.cutPop;
        piece.MakeDynamic(inherited - axis * settings.separationSpeed * lowShare + (lowIsSlice ? up : Vector3.zero));
        high.MakeDynamic(inherited + axis * settings.separationSpeed * (1f - lowShare) + (lowIsSlice ? Vector3.zero : up));
        // tip over outward: top away from the rest, so its cut face turns toward the gap
        slice.Body.angularVelocity = Vector3.Cross(Vector3.up, outward).normalized * settings.sliceTip;
        return true;
    }

    // the guide line closest to a world point (null if none are left)
    public Line NearestLine(Vector3 worldPoint)
    {
        Line nearest = null;
        float best = float.MaxValue;
        foreach (Line l in lines)
        {
            if (l.piece == null) continue;
            float d = (l.piece.transform.TransformPoint(new Vector3(l.x, 0f, 0f)) - worldPoint).sqrMagnitude;
            if (d < best) { best = d; nearest = l; }
        }
        return nearest;
    }

    void RemoveLine(Line l)
    {
        if (l == null || !lines.Remove(l)) return;
        if (l.ring != null) Destroy(l.ring.gameObject);
        if (highlighted == l) highlighted = null;
    }

    static readonly List<Vector3> scratchVertices = new();

    static float ClearOfVertices(Mesh mesh, float x)
    {
        mesh.GetVertices(scratchVertices); // no allocation, unlike mesh.vertices
        for (int attempt = 0; attempt < 8; attempt++)
        {
            bool clear = true;
            for (int i = 0; i < scratchVertices.Count; i++)
                if (Mathf.Abs(scratchVertices[i].x - x) < 0.0004f) { clear = false; break; }
            if (clear) return x;
            x += 0.0009f;
        }
        return x;
    }

    // slices a mesh once and throws the result away, so the first real cut doesn't pay for compiling the slicer
    // and growing its buffers (a noticeable hitch otherwise)
    public static void Prewarm(Mesh mesh)
    {
        if (mesh == null || !AxisSlicer.Slice(mesh, 0.0013f, out Mesh lowMesh, out Mesh highMesh)) return;
        Destroy(lowMesh);
        Destroy(highMesh);
    }

    // ---------- Leaving the board ----------

    // hands every piece over to the caller (e.g. to fling off the board): they're unparented, stop being physics
    // bodies, lose their cut lines, and get CutPiece shape info for whoever catches them. The caller owns them.
    public void TakePieces(List<Transform> into)
    {
        if (Taken) return;
        Taken = true;
        foreach (Line l in lines) if (l.ring != null) Destroy(l.ring.gameObject);
        lines.Clear();
        highlighted = null;

        foreach (SlicePiece p in pieces)
        {
            if (p == null) continue;
            p.Release();
            into.Add(p.transform);
        }
        pieces.Clear();
    }

    // middle of each piece still on the board (world)
    public void GetPieceCenters(List<Vector3> into)
    {
        foreach (SlicePiece p in pieces)
            if (p != null && p.gameObject.activeInHierarchy) into.Add(p.Center);
    }

    internal void Forget(SlicePiece piece) => pieces.Remove(piece);
}
