using System.Collections.Generic;
using UnityEngine;

// Generated round bowl: a spherical inside, a rim, a rounded outside and a flat foot. The object's origin is
// the bottom of the foot (put it on the counter). The mesh is generated (not saved) from the values below.
[ExecuteAlways]
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class BowlMesh : MonoBehaviour
{
    [Tooltip("Radius of the sphere the inside of the bowl is cut from (meters).")]
    [SerializeField, Min(0.01f)] float innerRadius = 0.08f;
    [Tooltip("Inside depth, from the bottom of the inside up to the rim (meters). At most the inner radius.")]
    [SerializeField, Min(0.005f)] float depth = 0.06f;
    [SerializeField, Min(0.001f)] float thickness = 0.006f;
    [SerializeField, Min(0.005f)] float footRadius = 0.04f;
    [SerializeField, Range(12, 96)] int segments = 40;
    [SerializeField, Range(3, 32)] int arcSteps = 12;

    Mesh mesh;

    // inside bottom and rim heights, and the inner sphere's center height (local)
    float CenterY => (innerRadius + thickness) * Mathf.Cos(Mathf.Asin(Mathf.Min(footRadius / (innerRadius + thickness), 0.99f)));
    public float InsideBottom => CenterY - innerRadius;
    public float RimHeight => InsideBottom + Depth;
    float Depth => Mathf.Min(depth, innerRadius);

    // local height and radius of a liquid surface filled to `fill` (0 = empty, 1 = to the rim)
    public float SurfaceHeight(float fill) => InsideBottom + Mathf.Clamp01(fill) * Depth;
    public float SurfaceRadius(float fill)
    {
        float dy = CenterY - SurfaceHeight(fill);
        return Mathf.Sqrt(Mathf.Max(0f, innerRadius * innerRadius - dy * dy));
    }

    // local height of the inside surface at `radius` from the middle (the rim height past the rim)
    public float InsideHeight(float radius)
    {
        float r = Mathf.Min(Mathf.Abs(radius), SurfaceRadius(1f));
        return CenterY - Mathf.Sqrt(Mathf.Max(0f, innerRadius * innerRadius - r * r));
    }

    public float RimRadius => SurfaceRadius(1f);

    void OnEnable() => Build();

#if UNITY_EDITOR
    void OnValidate()
    {
        UnityEditor.EditorApplication.delayCall += () => { if (this != null) Build(); };
    }
#endif

    void OnDestroy()
    {
        if (mesh == null) return;
        if (Application.isPlaying) Destroy(mesh);
        else DestroyImmediate(mesh);
    }

    public void Build()
    {
        if (mesh == null) mesh = new Mesh { name = "Bowl (generated)", hideFlags = HideFlags.DontSave };

        float cy = CenterY;
        float ri = innerRadius, ro = innerRadius + thickness;
        float rim = RimHeight;

        // profile (radius, height), traced clockwise around the wall's cross-section:
        // inside from the bottom up to the rim, across the rim, outside down to the foot, across the foot
        var sections = new List<List<Vector2>>();

        var inside = new List<Vector2>();
        float insideTop = Mathf.Acos(Mathf.Clamp((cy - rim) / ri, -1f, 1f));
        for (int i = 0; i <= arcSteps; i++)
        {
            float a = insideTop * i / arcSteps;
            inside.Add(new Vector2(ri * Mathf.Sin(a), cy - ri * Mathf.Cos(a)));
        }
        sections.Add(inside);

        float outsideTop = Mathf.Acos(Mathf.Clamp((cy - rim) / ro, -1f, 1f));
        sections.Add(new List<Vector2> { inside[^1], new(ro * Mathf.Sin(outsideTop), rim) });

        var outside = new List<Vector2>();
        float footAngle = Mathf.Asin(Mathf.Min(footRadius / ro, 0.99f));
        for (int i = 0; i <= arcSteps; i++)
        {
            float a = Mathf.Lerp(outsideTop, footAngle, i / (float)arcSteps);
            outside.Add(new Vector2(ro * Mathf.Sin(a), cy - ro * Mathf.Cos(a)));
        }
        sections.Add(outside);
        sections.Add(new List<Vector2> { outside[^1], new(0f, outside[^1].y) });

        var verts = new List<Vector3>();
        var normals = new List<Vector3>();
        var tris = new List<int>();
        foreach (var profile in sections) Lathe(profile, verts, normals, tris);

        mesh.Clear();
        mesh.SetVertices(verts);
        mesh.SetNormals(normals);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        GetComponent<MeshFilter>().sharedMesh = mesh;
    }

    // spins one smooth profile section around the Y axis
    void Lathe(List<Vector2> profile, List<Vector3> verts, List<Vector3> normals, List<int> tris)
    {
        int start = verts.Count;
        int ring = segments + 1; // duplicate seam column so UV-less smooth normals still close
        for (int k = 0; k < profile.Count; k++)
        {
            Vector2 tangent = profile[Mathf.Min(k + 1, profile.Count - 1)] - profile[Mathf.Max(k - 1, 0)];
            Vector2 n2 = new Vector2(-tangent.y, tangent.x).normalized; // outward for a clockwise trace
            for (int j = 0; j < ring; j++)
            {
                float a = 2f * Mathf.PI * j / segments;
                float c = Mathf.Cos(a), s = Mathf.Sin(a);
                verts.Add(new Vector3(profile[k].x * c, profile[k].y, profile[k].x * s));
                normals.Add(new Vector3(n2.x * c, n2.y, n2.x * s));
            }
        }

        for (int k = 0; k < profile.Count - 1; k++)
        {
            for (int j = 0; j < segments; j++)
            {
                int a = start + k * ring + j, b = a + 1, c = a + ring, d = c + 1;
                // wind so the face normal agrees with the vertex normals
                Vector3 faceNormal = Vector3.Cross(verts[c] - verts[a], verts[b] - verts[a]);
                Vector3 vertexNormal = normals[a] + normals[b] + normals[c] + normals[d];
                if (faceNormal.sqrMagnitude < 1e-12f) faceNormal = Vector3.Cross(verts[c] - verts[b], verts[d] - verts[b]); // a == b at the axis
                if (Vector3.Dot(faceNormal, vertexNormal) >= 0f)
                {
                    tris.Add(a); tris.Add(c); tris.Add(b);
                    tris.Add(b); tris.Add(c); tris.Add(d);
                }
                else
                {
                    tris.Add(a); tris.Add(b); tris.Add(c);
                    tris.Add(b); tris.Add(d); tris.Add(c);
                }
            }
        }
    }
}
