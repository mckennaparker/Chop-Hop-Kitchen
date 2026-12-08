using System.Collections.Generic;
using UnityEngine;

// One side of a polygon-shaped counter that surrounds the player (who stands at the polygon's center).
// Put the object at the polygon center and yaw it to face the side: the segment is built along its local +Z.
// Segments with the same sides / apothem / depth and yaws a multiple of 360/sides apart share their edges
// exactly, so several of them form one connected counter, like standing inside a pentagon or hexagon.
// Each segment can have its own height (e.g. a lower stove section).
//
// The mesh is generated (not saved), from the values below; change them in the inspector to reshape it.
[ExecuteAlways]
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class CounterSegment : MonoBehaviour
{
    [Tooltip("Number of sides of the full polygon (5 = pentagon, 6 = hexagon).")]
    [SerializeField, Range(3, 12)] int sides = 5;
    [Tooltip("Distance from the player (polygon center) to the counter's front edge, meters.")]
    [SerializeField, Min(0.05f)] float apothem = 0.3f;
    [Tooltip("Front-to-back depth of the counter top, meters.")]
    [SerializeField, Min(0.05f)] float depth = 0.5f;
    [Tooltip("Height of the counter top, meters.")]
    [SerializeField, Min(0.1f)] float height = 0.85f;
    [SerializeField, Min(0.005f)] float topThickness = 0.04f;
    [Tooltip("How far the cabinet below the top is set back from the front edge (toe room), meters.")]
    [SerializeField, Min(0f)] float toeKick = 0.06f;
    [SerializeField] bool addCollider = true;

    Mesh mesh;

    public int Sides => sides;
    public float Apothem => apothem;
    public float Depth => depth;
    public float Height => height;

    // world position on this segment's top surface, `distance` meters out from the polygon center along the
    // segment's middle and `sideways` meters to the right of it
    public Vector3 PointOnTop(float distance, float sideways = 0f)
        => transform.TransformPoint(new Vector3(sideways, height, distance));

    // half the segment's width at a given distance from the polygon center
    public float HalfWidthAt(float distance) => distance * Mathf.Tan(Mathf.PI / sides);

    void OnEnable() => Build();

#if UNITY_EDITOR
    void OnValidate()
    {
        // building touches components, which Unity doesn't allow inside OnValidate itself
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
        if (mesh == null)
        {
            mesh = new Mesh { name = "CounterSegment (generated)", hideFlags = HideFlags.DontSave };
        }

        var verts = new List<Vector3>();
        var tris = new List<int>();
        float tan = Mathf.Tan(Mathf.PI / sides);
        float back = apothem + depth;

        // top slab, full depth
        AddWedgePrism(verts, tris, apothem, back, height - topThickness, height, tan);
        // cabinet below it, set back for toe room
        float baseFront = Mathf.Min(apothem + toeKick, back - 0.01f);
        AddWedgePrism(verts, tris, baseFront, back, 0f, height - topThickness, tan);

        mesh.Clear();
        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();

        GetComponent<MeshFilter>().sharedMesh = mesh;

        var col = GetComponent<MeshCollider>();
        if (addCollider)
        {
            if (col == null) col = gameObject.AddComponent<MeshCollider>();
            col.sharedMesh = null; // force a refresh
            col.sharedMesh = mesh;
        }
        else if (col != null)
        {
            if (Application.isPlaying) Destroy(col);
            else DestroyImmediate(col);
        }
    }

    // a block whose footprint is the slice of the polygon between distances r0 and r1 from the center
    static void AddWedgePrism(List<Vector3> verts, List<int> tris, float r0, float r1, float y0, float y1, float tan)
    {
        Vector2[] foot =
        {
            new(-r0 * tan, r0), new(r0 * tan, r0), // front edge, left to right
            new(r1 * tan, r1), new(-r1 * tan, r1), // back edge, right to left
        };
        Vector3 center = new(0f, (y0 + y1) * 0.5f, (r0 + r1) * 0.5f);

        Vector3 B(int i) => new(foot[i].x, y0, foot[i].y);
        Vector3 T(int i) => new(foot[i].x, y1, foot[i].y);

        AddQuad(verts, tris, center, T(0), T(1), T(2), T(3)); // top
        AddQuad(verts, tris, center, B(3), B(2), B(1), B(0)); // bottom
        for (int i = 0; i < 4; i++)
        {
            int j = (i + 1) % 4;
            AddQuad(verts, tris, center, B(i), B(j), T(j), T(i)); // sides
        }
    }

    // separate vertices per face so normals stay flat; winding fixed to face away from the block's center
    static void AddQuad(List<Vector3> verts, List<int> tris, Vector3 blockCenter, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        Vector3 normal = Vector3.Cross(b - a, c - a);
        Vector3 faceCenter = (a + b + c + d) * 0.25f;
        if (Vector3.Dot(normal, faceCenter - blockCenter) < 0f)
        {
            (b, d) = (d, b); // the face's normal (cross(b - a, c - a)) must point outward to be the visible side
        }

        int start = verts.Count;
        verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
        tris.Add(start); tris.Add(start + 1); tris.Add(start + 2);
        tris.Add(start); tris.Add(start + 2); tris.Add(start + 3);
    }
}
