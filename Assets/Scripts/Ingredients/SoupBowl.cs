using System.Collections.Generic;
using UnityEngine;

// A serving bowl a waiter carries to the pot and scoops soup into. Each serving of soup raises the
// level (it rises smoothly); pieces served with it float in it, poking out of the surface. Put it on the bowl
// object (the one with BowlMesh, unscaled). The soup surface is a flat disc renderer (e.g. a squashed cylinder)
// that's moved and sized to match the level.
public class SoupBowl : IngredientTarget
{
    [SerializeField] BowlMesh bowl;
    [Tooltip("Flat disc for the soup surface; its X/Z scale is set to the surface diameter.")]
    [SerializeField] Transform soupSurface;

    [Header("Filling")]
    [Tooltip("How much each serving fills the bowl (1 = to the rim).")]
    [SerializeField, Range(0.05f, 1f)] float fillPerServing = 0.4f;
    [SerializeField, Range(0.1f, 1f)] float maxFill = 0.8f;
    [Tooltip("Fill per second the level rises at.")]
    [SerializeField, Min(0.05f)] float riseSpeed = 1.5f;

    [Header("Pieces")]
    [SerializeField, Min(1)] int maxPieces = 10;
    [Tooltip("Pieces float within this fraction of the surface's radius from the middle.")]
    [SerializeField, Range(0f, 1f)] float pieceSpread = 0.55f;
    [SerializeField, Range(0.2f, 1.5f)] float pieceScale = 0.7f;

    float fill, shownFill;
    class Floating { public Transform piece; public Vector2 offset; public float heightAboveFace; }
    readonly List<Floating> pieces = new();

    public float Fill => fill;

    protected override void Awake()
    {
        base.Awake();
        if (bowl == null) bowl = GetComponent<BowlMesh>();
        ApplySurface();
    }

    public override Vector3 ReserveLandingPoint(bool liquid)
    {
        float level = Mathf.Max(shownFill, 0.25f);
        Vector2 r = liquid ? Vector2.zero : Random.insideUnitCircle * (bowl.SurfaceRadius(level) * pieceSpread);
        return transform.TransformPoint(new Vector3(r.x, bowl.SurfaceHeight(level), r.y));
    }

    protected override void OnLand(Transform piece, bool liquid)
    {
        if (liquid)
        {
            // the bowl's soup takes on the color of the soup poured in (the pot's tint, if it had one)
            if (soupSurface != null && piece.TryGetComponent(out Renderer blob) && blob.HasPropertyBlock()
                && soupSurface.TryGetComponent(out Renderer surface))
            {
                var block = new MaterialPropertyBlock();
                blob.GetPropertyBlock(block);
                surface.SetPropertyBlock(block);
            }
            Destroy(piece.gameObject);
            fill = Mathf.Min(maxFill, fill + fillPerServing);
            return;
        }

        piece.SetParent(transform, true);
        piece.localScale *= pieceScale;
        Vector3 local = transform.InverseTransformPoint(piece.position);
        Vector2 offset = new(local.x, local.z);
        float radius = bowl.SurfaceRadius(Mathf.Max(shownFill, 0.25f)) * pieceSpread;
        if (offset.magnitude > radius) offset = offset.normalized * radius;
        var f = new Floating { piece = piece, offset = offset };
        pieces.Add(f);
        Settle(f);

        while (pieces.Count > maxPieces)
        {
            if (pieces[0].piece != null) Destroy(pieces[0].piece.gameObject);
            pieces.RemoveAt(0);
        }
    }

    void Update()
    {
        if (Mathf.Approximately(shownFill, fill)) return;
        shownFill = Mathf.MoveTowards(shownFill, fill, riseSpeed * Time.deltaTime);
        ApplySurface();
        foreach (Floating f in pieces) if (f.piece != null) Follow(f);
    }

    float FaceHeight => bowl.SurfaceHeight(Mathf.Max(shownFill, 0.15f)); // local height of the soup surface

    // floats a newly landed piece in the soup and remembers how high it sits relative to the surface
    void Settle(Floating f)
    {
        Vector3 surface = transform.TransformPoint(new Vector3(f.offset.x, FaceHeight, f.offset.y));
        CutPiece.Float(f.piece, surface, transform.up);
        f.heightAboveFace = f.piece.localPosition.y - FaceHeight;
    }

    // keeps its rotation; rides the surface up as the bowl fills
    void Follow(Floating f)
    {
        Vector3 p = f.piece.localPosition;
        p.y = FaceHeight + f.heightAboveFace;
        f.piece.localPosition = p;
    }

    void ApplySurface()
    {
        if (soupSurface == null || bowl == null) return;
        bool visible = shownFill > 0.01f;
        if (soupSurface.gameObject.activeSelf != visible) soupSurface.gameObject.SetActive(visible);
        if (!visible) return;

        float diameter = bowl.SurfaceRadius(shownFill) * 2f;
        soupSurface.localPosition = new Vector3(0f, bowl.SurfaceHeight(shownFill), 0f);
        soupSurface.localScale = new Vector3(diameter, soupSurface.localScale.y, diameter);
    }

    protected override Vector3 SplashPoint(Vector3 landedAt) =>
        transform.TransformPoint(new Vector3(0f, bowl.SurfaceHeight(Mathf.Max(shownFill, 0.15f)), 0f));

    public override void ClearContents()
    {
        foreach (Floating f in pieces) if (f.piece != null) Destroy(f.piece.gameObject);
        pieces.Clear();
        fill = shownFill = 0f;
        ApplySurface();
    }
}
