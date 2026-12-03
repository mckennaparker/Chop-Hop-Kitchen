using System.Collections.Generic;
using UnityEngine;

// Slices an ingredient mesh straight across its length: by the plane x = cutX (mesh space). Ingredients are always
// cut this way, which keeps it simple and cheap: every buffer is reused, so a cut makes next to no garbage (a
// general-purpose slicer like EzySlice allocates close to a megabyte per cut, which shows up as GC hitches).
//
// Input: submesh 0 = the outside (skin), optional submesh 1 = earlier cut faces. Output: two meshes, the low side
// (x < cutX) and the high side (x > cutX), each with submesh 0 = its part of the skin and submesh 1 = its part of
// the earlier cut faces plus the new cut face. The new face is a fan around the axis point (cutX, 0, 0), which
// works because an ingredient's cross-section is a ring around its axis.
public static class AxisSlicer
{
    class Side
    {
        public readonly List<Vector3> positions = new(1024);
        public readonly List<Vector3> normals = new(1024);
        public readonly List<Vector2> uvs = new(1024);
        public readonly List<int> skin = new(4096);
        public readonly List<int> flesh = new(1024);
        public int[] remap = new int[0]; // source vertex -> vertex here (-1 = not added yet)

        public void Begin(int sourceVertexCount)
        {
            positions.Clear(); normals.Clear(); uvs.Clear(); skin.Clear(); flesh.Clear();
            if (remap.Length < sourceVertexCount) remap = new int[sourceVertexCount];
            for (int i = 0; i < sourceVertexCount; i++) remap[i] = -1;
        }

        public int Add(Vector3 p, Vector3 n, Vector2 uv)
        {
            positions.Add(p); normals.Add(n); uvs.Add(uv);
            return positions.Count - 1;
        }

        public Mesh Build(string name)
        {
            var mesh = new Mesh { name = name };
            if (positions.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(positions);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(skin, 0, false);
            mesh.SetTriangles(flesh, 1, false);
            mesh.RecalculateBounds();
            return mesh;
        }
    }

    static readonly Side low = new(), high = new();
    static readonly List<Vector3> srcPositions = new(1024), srcNormals = new(1024);
    static readonly List<Vector2> srcUVs = new(1024);
    static readonly List<int> srcTriangles = new(4096);

    // one clipped corner: either a source vertex (index >= 0) or a point on an edge (index -1)
    struct Corner { public int index; public Vector3 p, n; public Vector2 uv; }
    static readonly Corner[] polygon = new Corner[4];

    const float CapUVScale = 8f; // cut face texture coordinates per meter (planar, across the face)

    // slices `mesh` at x = cutX. False (and no meshes) if everything is on one side.
    public static bool Slice(Mesh mesh, float cutX, out Mesh lowMesh, out Mesh highMesh)
    {
        lowMesh = highMesh = null;
        mesh.GetVertices(srcPositions);
        mesh.GetNormals(srcNormals);
        mesh.GetUVs(0, srcUVs);
        int count = srcPositions.Count;
        bool hasNormals = srcNormals.Count == count, hasUVs = srcUVs.Count == count;

        low.Begin(count);
        high.Begin(count);
        int lowCap = -1, highCap = -1; // fan centers of the new cut face, added on first use

        for (int submesh = 0; submesh < mesh.subMeshCount && submesh < 2; submesh++)
        {
            mesh.GetTriangles(srcTriangles, submesh);
            bool isSkin = submesh == 0;
            for (int t = 0; t + 2 < srcTriangles.Count; t += 3)
            {
                int a = srcTriangles[t], b = srcTriangles[t + 1], c = srcTriangles[t + 2];
                float da = srcPositions[a].x - cutX, db = srcPositions[b].x - cutX, dc = srcPositions[c].x - cutX;
                bool aHigh = da >= 0f, bHigh = db >= 0f, cHigh = dc >= 0f;

                if (aHigh == bHigh && bHigh == cHigh)
                {
                    Side side = aHigh ? high : low;
                    List<int> list = isSkin ? side.skin : side.flesh;
                    list.Add(Source(side, a, hasNormals, hasUVs));
                    list.Add(Source(side, b, hasNormals, hasUVs));
                    list.Add(Source(side, c, hasNormals, hasUVs));
                    continue;
                }

                // crosses the plane: clip it to each side, and (skin only) add its bit of the new cut face
                Clip(low, false, a, b, c, da, db, dc, isSkin, hasNormals, hasUVs);
                Clip(high, true, a, b, c, da, db, dc, isSkin, hasNormals, hasUVs);
                if (!isSkin) continue;

                // the two points where this triangle crosses the plane
                Vector3 p = default, q = default;
                int found = 0;
                Crossing(a, b, da, db, ref p, ref q, ref found);
                Crossing(b, c, db, dc, ref p, ref q, ref found);
                Crossing(c, a, dc, da, ref p, ref q, ref found);
                if (found < 2 || (p - q).sqrMagnitude < 1e-12f) continue;

                var center = new Vector3(cutX, 0f, 0f);
                if (lowCap < 0) lowCap = low.Add(center, Vector3.right, Vector2.zero);
                if (highCap < 0) highCap = high.Add(center, Vector3.left, Vector2.zero);
                // wind each fan triangle to face out of its side: +X for the low side, -X for the high side
                bool facesPlusX = Vector3.Cross(p - center, q - center).x > 0f;
                AddCap(low, lowCap, p, q, Vector3.right, facesPlusX);
                AddCap(high, highCap, p, q, Vector3.left, !facesPlusX);
            }
        }

        if (low.skin.Count == 0 || high.skin.Count == 0) return false;
        lowMesh = low.Build($"{mesh.name} (low)");
        highMesh = high.Build($"{mesh.name} (high)");
        return true;
    }

    static int Source(Side side, int i, bool hasNormals, bool hasUVs)
    {
        int at = side.remap[i];
        if (at >= 0) return at;
        at = side.Add(srcPositions[i], hasNormals ? srcNormals[i] : Vector3.up, hasUVs ? srcUVs[i] : Vector2.zero);
        side.remap[i] = at;
        return at;
    }

    static Corner Lerp(int i, int j, float di, float dj, bool hasNormals, bool hasUVs)
    {
        float t = di / (di - dj);
        Vector3 p = Vector3.Lerp(srcPositions[i], srcPositions[j], t);
        Vector3 n = hasNormals ? Vector3.Lerp(srcNormals[i], srcNormals[j], t).normalized : Vector3.up;
        Vector2 uv = hasUVs ? Vector2.Lerp(srcUVs[i], srcUVs[j], t) : Vector2.zero;
        return new Corner { index = -1, p = p, n = n, uv = uv };
    }

    // keeps the part of triangle a-b-c on one side (Sutherland-Hodgman against one plane), fanned into triangles
    static void Clip(Side side, bool keepHigh, int a, int b, int c, float da, float db, float dc,
                     bool isSkin, bool hasNormals, bool hasUVs)
    {
        int n = 0;
        ClipEdge(keepHigh, a, b, da, db, ref n, hasNormals, hasUVs);
        ClipEdge(keepHigh, b, c, db, dc, ref n, hasNormals, hasUVs);
        ClipEdge(keepHigh, c, a, dc, da, ref n, hasNormals, hasUVs);
        if (n < 3) return;

        List<int> list = isSkin ? side.skin : side.flesh;
        int first = Index(side, polygon[0], hasNormals, hasUVs);
        int previous = Index(side, polygon[1], hasNormals, hasUVs);
        for (int k = 2; k < n; k++)
        {
            int current = Index(side, polygon[k], hasNormals, hasUVs);
            list.Add(first); list.Add(previous); list.Add(current);
            previous = current;
        }
    }

    // edge i->j: emits i if it's kept, then the crossing point if the edge crosses the plane
    static void ClipEdge(bool keepHigh, int i, int j, float di, float dj, ref int n, bool hasNormals, bool hasUVs)
    {
        bool iIn = keepHigh ? di >= 0f : di < 0f;
        bool jIn = keepHigh ? dj >= 0f : dj < 0f;
        if (iIn && n < polygon.Length) polygon[n++] = new Corner { index = i };
        if (iIn != jIn && n < polygon.Length) polygon[n++] = Lerp(i, j, di, dj, hasNormals, hasUVs);
    }

    static int Index(Side side, Corner corner, bool hasNormals, bool hasUVs) =>
        corner.index >= 0 ? Source(side, corner.index, hasNormals, hasUVs) : side.Add(corner.p, corner.n, corner.uv);

    static void Crossing(int i, int j, float di, float dj, ref Vector3 p, ref Vector3 q, ref int found)
    {
        if ((di >= 0f) == (dj >= 0f)) return;
        Vector3 point = Vector3.Lerp(srcPositions[i], srcPositions[j], di / (di - dj));
        if (found == 0) p = point; else q = point;
        found++;
    }

    static void AddCap(Side side, int center, Vector3 p, Vector3 q, Vector3 normal, bool keepOrder)
    {
        int ip = side.Add(p, normal, new Vector2(p.z, p.y) * CapUVScale);
        int iq = side.Add(q, normal, new Vector2(q.z, q.y) * CapUVScale);
        side.flesh.Add(center);
        side.flesh.Add(keepOrder ? ip : iq);
        side.flesh.Add(keepOrder ? iq : ip);
    }
}
