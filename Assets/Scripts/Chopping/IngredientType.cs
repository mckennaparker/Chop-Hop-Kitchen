using UnityEngine;
using UnityEngine.Serialization;

// One kind of ingredient for the cutting board (cucumber, carrot, apple...): its shape, colors and how many
// times it can be sliced. The mesh is a simple lathe (a profile spun around the local X axis), generated on
// first use: the ingredient lies along X on the board and is sliced across it (cut planes face along X).
[CreateAssetMenu(menuName = "Chop Hop/Ingredient Type", fileName = "Ingredient")]
public class IngredientType : ScriptableObject
{
    public enum Shape
    {
        Capsule, // long with rounded ends (cucumber, zucchini)
        Taper,   // thick rounded end narrowing to a point (carrot)
        Round,   // ball, squashed or stretched along the axis (apple, tomato)
    }

    [Header("Shape")]
    public Shape shape = Shape.Capsule;
    [Tooltip("Length along the axis (meters).")]
    [Min(0.01f)] public float length = 0.2f;
    [Tooltip("Widest radius (meters).")]
    [Min(0.005f)] public float radius = 0.025f;
    [Tooltip("Capsule: how square the ends are (2 = round, higher = blunter).")]
    [Range(2f, 12f)] public float endBluntness = 5f;
    [Tooltip("Slight bulges along the length, for a less perfect look (fraction of the radius).")]
    [Range(0f, 0.2f)] public float lumpiness = 0.04f;
    [Range(8, 48)] public int sides = 24;
    [Range(4, 64)] public int rings = 24;

    [Header("Look")]
    public Color skinColor = new(0.2f, 0.45f, 0.15f);
    [Tooltip("Color of the cut faces.")]
    public Color fleshColor = new(0.75f, 0.9f, 0.55f);

    [Header("Cutting")]
    [Tooltip("Guide cuts it always gets: 1 = cut in half (apple), more = sliced into rounds (cucumber). One chop each.")]
    [FormerlySerializedAs("maxCuts"), Min(1)] public int cuts = 1;
    [Tooltip("Taper: radius at the narrow end (fraction of the radius).")]
    [Range(0.05f, 1f)] public float tipRadius = 0.3f;
    [Tooltip("Guide lines keep at least this far (fraction of the length) from each end.")]
    [Range(0f, 0.4f)] public float endMargin = 0.12f;

    Mesh mesh;

    public float HalfLength => length * 0.5f;

    // radius of the ingredient at `x` along its axis (local, meters)
    public float RadiusAt(float x)
    {
        float t = Mathf.Clamp(x / HalfLength, -1f, 1f); // -1..1 along the length
        float r;
        switch (shape)
        {
            case Shape.Taper:
            {
                // thick end at -X with a rounded cap, tapering to a rounded, blunt tip at +X
                float s = (t + 1f) * 0.5f, cap = 0.12f, tip = 0.05f;
                if (s < cap) r = Mathf.Sqrt(Mathf.Max(0f, 1f - Mathf.Pow((cap - s) / cap, 2f)));
                else r = Mathf.Lerp(1f, tipRadius, (s - cap) / (1f - cap));
                if (s > 1f - tip) r *= Mathf.Sqrt(Mathf.Max(0f, 1f - Mathf.Pow((s - (1f - tip)) / tip, 2f)));
                break;
            }
            case Shape.Round:
                r = Mathf.Sqrt(Mathf.Max(0f, 1f - t * t));
                break;
            default:
                r = Mathf.Pow(Mathf.Max(0f, 1f - Mathf.Pow(Mathf.Abs(t), endBluntness)), 1f / endBluntness);
                break;
        }
        float lumps = 1f + lumpiness * Mathf.Sin(t * 7.3f + 1.1f) * Mathf.Sin(t * 3.1f);
        return radius * r * lumps;
    }

    // how many of its cuts fit with guide lines at least `minSpacing` apart (and from the end margins); at least 1,
    // a single cut through the middle, which any ingredient can take
    public int CutsThatFit(float minSpacing)
    {
        float span = length * (1f - 2f * endMargin);
        int n = Mathf.Max(1, cuts);
        while (n > 1 && span / (n + 1f) < minSpacing) n--;
        return n;
    }

    // local x of the i-th of `cuts` evenly spaced cut lines
    public float CutX(int i, int cuts)
    {
        float span = length * (1f - 2f * endMargin);
        return -span * 0.5f + span * (i + 1f) / (cuts + 1f);
    }

    public Mesh Mesh => mesh != null ? mesh : mesh = BuildMesh();

    void OnValidate()
    {
        if (mesh != null) { DestroyImmediate(mesh); mesh = null; }
    }

    // lathe around the X axis, poles at both ends, smooth normals from the profile slope
    Mesh BuildMesh()
    {
        int ringsN = rings, sidesN = sides;
        int cols = sidesN + 1;
        var vertices = new Vector3[(ringsN + 1) * cols];
        var normals = new Vector3[vertices.Length];
        var uvs = new Vector2[vertices.Length];
        var tris = new int[ringsN * sidesN * 6];

        float dx = length / ringsN;
        for (int i = 0; i <= ringsN; i++)
        {
            // cosine spacing packs rings toward the ends, where the profile curves most
            float u = (1f - Mathf.Cos(Mathf.PI * i / ringsN)) * 0.5f;
            float x = -HalfLength + length * u;
            float r = RadiusAt(x);
            float slope = (RadiusAt(x + dx * 0.25f) - RadiusAt(x - dx * 0.25f)) / (dx * 0.5f);
            if (i == 0) slope = 1e4f;          // poles: normal points straight out along the axis
            if (i == ringsN) slope = -1e4f;
            for (int j = 0; j <= sidesN; j++)
            {
                float a = j / (float)sidesN * Mathf.PI * 2f;
                float c = Mathf.Cos(a), s = Mathf.Sin(a);
                int k = i * cols + j;
                vertices[k] = new Vector3(x, r * c, r * s);
                normals[k] = new Vector3(-slope, c, s).normalized;
                uvs[k] = new Vector2(j / (float)sidesN, u);
            }
        }

        int t = 0;
        for (int i = 0; i < ringsN; i++)
            for (int j = 0; j < sidesN; j++)
            {
                int a = i * cols + j, b = a + cols;
                tris[t++] = a; tris[t++] = a + 1; tris[t++] = b;
                tris[t++] = a + 1; tris[t++] = b + 1; tris[t++] = b;
            }

        var m = new Mesh { name = $"{name} (generated)", hideFlags = HideFlags.DontSave };
        m.vertices = vertices;
        m.normals = normals;
        m.uv = uvs;
        m.triangles = tris;
        m.RecalculateTangents();
        m.RecalculateBounds();
        return m;
    }
}
