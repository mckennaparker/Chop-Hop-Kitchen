using UnityEngine;

// Generated capsule ("pill") whose UVs wrap a texture around it like a label: U goes once around (0.5 = the
// front, +Z), V goes from the bottom (0) to the top (1) by height. So a texture painted in bands (shoes,
// trousers, shirt, face, hair) lands at those heights, with the face on the front. The origin is the bottom.
// The mesh is generated (not saved) from the values below.
[ExecuteAlways]
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class PillMesh : MonoBehaviour
{
    [SerializeField, Min(0.02f)] float height = 1f;
    [SerializeField, Min(0.01f)] float radius = 0.18f;
    [SerializeField, Range(8, 96)] int segments = 40;
    [SerializeField, Range(2, 32)] int capSteps = 10;

    Mesh mesh;

    public float Height => height;
    public float Radius => Mathf.Min(radius, height * 0.5f);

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
        if (mesh == null) mesh = new Mesh { name = "Pill (generated)", hideFlags = HideFlags.DontSave };

        float r = Radius;
        // profile rings from the bottom pole to the top pole: (ring radius, height, normal up-component)
        int rings = capSteps * 2 + 2;
        var profile = new Vector3[rings];
        for (int i = 0; i <= capSteps; i++)
        {
            float a = Mathf.PI * 0.5f * i / capSteps; // 0 = bottom pole, 90 deg = equator
            profile[i] = new Vector3(r * Mathf.Sin(a), r - r * Mathf.Cos(a), -Mathf.Cos(a));
        }
        for (int i = 0; i <= capSteps; i++)
        {
            float a = Mathf.PI * 0.5f * i / capSteps; // 0 = equator, 90 deg = top pole
            profile[capSteps + 1 + i] = new Vector3(r * Mathf.Cos(a), height - r + r * Mathf.Sin(a), Mathf.Sin(a));
        }

        int ring = segments + 1; // duplicate seam column for the UV wrap
        var verts = new Vector3[rings * ring];
        var normals = new Vector3[verts.Length];
        var uvs = new Vector2[verts.Length];
        for (int k = 0; k < rings; k++)
        {
            Vector3 p = profile[k];
            float horizontal = Mathf.Sqrt(Mathf.Max(0f, 1f - p.z * p.z));
            for (int j = 0; j < ring; j++)
            {
                float u = j / (float)segments;
                float a = 2f * Mathf.PI * (u - 0.5f); // u = 0.5 faces +Z
                float s = Mathf.Sin(a), c = Mathf.Cos(a);
                int v = k * ring + j;
                verts[v] = new Vector3(p.x * s, p.y, p.x * c);
                normals[v] = new Vector3(horizontal * s, p.z, horizontal * c);
                uvs[v] = new Vector2(u, p.y / height);
            }
        }

        var tris = new int[(rings - 1) * segments * 6];
        int t = 0;
        for (int k = 0; k < rings - 1; k++)
        {
            for (int j = 0; j < segments; j++)
            {
                int a = k * ring + j, b = a + 1, c = a + ring, d = c + 1;
                // wind so the faces point outward (agree with the normals)
                Vector3 face = Vector3.Cross(verts[c] - verts[a], verts[b] - verts[a]);
                if (face.sqrMagnitude < 1e-12f) face = Vector3.Cross(verts[c] - verts[b], verts[d] - verts[b]);
                bool forward = Vector3.Dot(face, normals[a] + normals[b] + normals[c] + normals[d]) >= 0f;
                if (forward) { tris[t++] = a; tris[t++] = c; tris[t++] = b; tris[t++] = b; tris[t++] = c; tris[t++] = d; }
                else { tris[t++] = a; tris[t++] = b; tris[t++] = c; tris[t++] = b; tris[t++] = d; tris[t++] = c; }
            }
        }

        mesh.Clear();
        mesh.vertices = verts;
        mesh.normals = normals;
        mesh.uv = uvs;
        mesh.triangles = tris;
        mesh.RecalculateBounds();
        GetComponent<MeshFilter>().sharedMesh = mesh;
    }
}
