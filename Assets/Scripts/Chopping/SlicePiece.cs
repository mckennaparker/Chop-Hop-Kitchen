using UnityEngine;

// One piece of a SliceableIngredient: the whole thing before it's cut, then each slice. Its mesh keeps the
// ingredient's local frame (axis = local X), spanning X0..X1 along it; CutLow / CutHigh say whether those ends
// are flat cut faces. Destroys the sliced mesh it owns when it goes.
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer), typeof(Rigidbody))]
public class SlicePiece : MonoBehaviour
{
    public SliceableIngredient Owner { get; private set; }
    public IngredientType Type { get; private set; }
    public float X0 { get; private set; }
    public float X1 { get; private set; }
    public bool CutLow { get; private set; }
    public bool CutHigh { get; private set; }
    public Rigidbody Body { get; private set; }
    public Mesh Mesh => filter.sharedMesh;

    // middle of the piece (world)
    public Vector3 Center => transform.TransformPoint(new Vector3((X0 + X1) * 0.5f, 0f, 0f));

    MeshFilter filter;
    MeshRenderer meshRenderer;
    BoxCollider box; // a box around the piece: nothing to cook on every cut, unlike a convex mesh collider
    MaterialPropertyBlock block;
    bool ownsMesh;
    MeshFilter glowFilter;     // white glow shell over the piece (same mesh), when it's time to chop
    MeshRenderer glowRenderer;
    MaterialPropertyBlock glowBlock;
    float glow;
    int glowMaterialCount; // materials assigned to the glow renderer (one per submesh)
    static readonly int IntensityId = Shader.PropertyToID("_Intensity");

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");

    internal void Setup(SliceableIngredient owner, Mesh mesh, bool owns, float x0, float x1, bool cutLow, bool cutHigh,
                        SliceableIngredient.Settings settings, IngredientType type)
    {
        Owner = owner;
        Type = type;
        filter = GetComponent<MeshFilter>();
        meshRenderer = GetComponent<MeshRenderer>();
        meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
        Body = GetComponent<Rigidbody>();
        Body.mass = settings.pieceMass;
        Body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        Body.linearDamping = 0.6f;
        Body.angularDamping = 4f; // slices (cones especially) settle instead of rolling away
        Body.interpolation = RigidbodyInterpolation.Interpolate;
        Body.isKinematic = true;

        box = gameObject.AddComponent<BoxCollider>();
        if (settings.pieceMaterial != null) box.sharedMaterial = settings.pieceMaterial;

        block = new MaterialPropertyBlock();
        Reshape(mesh, owns, x0, x1, cutLow, cutHigh, settings);
    }

    SliceableIngredient.Settings settings;
    Material[] oneMaterial, twoMaterials;

    internal void Reshape(Mesh mesh, bool owns, float x0, float x1, bool cutLow, bool cutHigh) =>
        Reshape(mesh, owns, x0, x1, cutLow, cutHigh, settings);

    void Reshape(Mesh mesh, bool owns, float x0, float x1, bool cutLow, bool cutHigh, SliceableIngredient.Settings s)
    {
        settings = s;
        if (ownsMesh && filter.sharedMesh != null && filter.sharedMesh != mesh) Destroy(filter.sharedMesh);
        ownsMesh = owns;
        filter.sharedMesh = mesh;
        X0 = x0; X1 = x1; CutLow = cutLow; CutHigh = cutHigh;

        // outside + cut faces (AxisSlicer puts the cut faces in submesh 1)
        Material[] materials = mesh.subMeshCount > 1 ? (twoMaterials ??= new[] { s.skinMaterial, s.fleshMaterial })
                                                     : (oneMaterial ??= new[] { s.skinMaterial });
        meshRenderer.sharedMaterials = materials;
        for (int i = 0; i < materials.Length; i++)
        {
            Color c = i == 0 ? Type.skinColor : Type.fleshColor;
            block.Clear();
            block.SetColor(BaseColorId, c);
            block.SetColor(ColorId, c);
            meshRenderer.SetPropertyBlock(block, i);
        }

        Bounds b = mesh.bounds;
        box.center = b.center;
        box.size = b.size;

        if (glowFilter != null) { glowFilter.sharedMesh = mesh; glow = -1f; } // re-apply (submesh count may change)
    }

    // 0 = off .. 1 = fully lit (needs Settings.glowMaterial)
    internal void SetGlow(float amount)
    {
        if (settings == null || settings.glowMaterial == null) return;
        if (glowRenderer == null)
        {
            if (amount <= 0f) return;
            var go = new GameObject("Glow");
            go.layer = gameObject.layer;
            go.transform.SetParent(transform, false);
            glowFilter = go.AddComponent<MeshFilter>();
            glowFilter.sharedMesh = filter.sharedMesh;
            glowRenderer = go.AddComponent<MeshRenderer>();
            glowRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            glowRenderer.receiveShadows = false;
            glowBlock = new MaterialPropertyBlock();
            glow = -1f;
        }
        if (Mathf.Abs(amount - glow) < 0.005f) return;
        glow = amount;
        glowRenderer.enabled = amount > 0.001f;
        if (!glowRenderer.enabled) return;
        // one per submesh (skin and cut faces)
        int count = Mathf.Max(1, filter.sharedMesh != null ? filter.sharedMesh.subMeshCount : 1);
        if (glowMaterialCount != count)
        {
            var mats = new Material[count];
            for (int i = 0; i < count; i++) mats[i] = settings.glowMaterial;
            glowRenderer.sharedMaterials = mats;
            glowMaterialCount = count;
        }
        glowBlock.SetFloat(IntensityId, amount);
        glowRenderer.SetPropertyBlock(glowBlock);
    }

    internal void MakeDynamic(Vector3 velocity)
    {
        if (Body.isKinematic)
        {
            // start from where it is now (it may have been moved or scaled while kinematic), so it doesn't lurch
            Body.position = transform.position;
            Body.rotation = transform.rotation;
            Body.isKinematic = false;
            Body.WakeUp();
        }
        Body.linearVelocity = velocity;
    }

    // leaves the ingredient for good (flung off the board): a plain kinematic piece the caller moves
    internal void Release()
    {
        if (!Body.isKinematic)
        {
            Body.linearVelocity = Vector3.zero;
            Body.angularVelocity = Vector3.zero;
        }
        Body.isKinematic = true;
        // interpolation would keep pulling it back to its last physics pose, so it would lag behind whatever
        // carries it now (its flight, then the plate in a waiter's hands)
        Body.interpolation = RigidbodyInterpolation.None;
        box.enabled = false; // it flies along a scripted path; nothing should knock it off
        SetGlow(0f);
        transform.SetParent(null, true);
        name = $"{Type.name} piece";

        // shape info for laying it down: flat side down if it has one, otherwise resting on its side
        if (!TryGetComponent(out CutPiece cut)) cut = gameObject.AddComponent<CutPiece>();
        float half = (X1 - X0) * 0.5f;
        if (CutLow)       { cut.localBulge = Vector3.right; cut.localFlatOffset = X0; }  // flat face at X0
        else if (CutHigh) { cut.localBulge = Vector3.left;  cut.localFlatOffset = -X1; } // flat face at X1
        else              { cut.localBulge = Vector3.up;    cut.localFlatOffset = -Type.radius; } // whole: lies on its side
        cut.localRadius = Mathf.Max(half, Type.radius);
        Owner = null;
    }

    void OnDestroy()
    {
        if (Owner != null) Owner.Forget(this);
        if (ownsMesh && filter != null && filter.sharedMesh != null) Destroy(filter.sharedMesh);
    }
}
