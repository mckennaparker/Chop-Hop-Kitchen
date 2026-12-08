using System.Collections.Generic;
using UnityEngine;

// The plate at the plating station. Pieces swiped right off the cutting board land straight on the plate,
// flat side down, laid out in a spiral from the middle so the order builds up into a dish.
// When a plated order is finished a waiter takes the plate (TakePlate: it hops onto the waiter's tray) and a
// fresh one pops into its place (PlacePlate).
//
// Put it on an UNSCALED object at the spot on the counter where the plate sits (its origin = the counter top).
// Each piece remembers its order, so a waiter only takes that order's food: anything for the next order that
// lands before the swap moves over to the fresh plate.
public class PlatingStation : IngredientTarget
{
    [Tooltip("Plate prefab (a BowlMesh, origin at its bottom). Fresh plates are made from it.")]
    [SerializeField] GameObject platePrefab;
    [Tooltip("The plate on the station right now. Empty = one is made from the prefab.")]
    [SerializeField] Transform plate;

    [Header("Arranging")]
    [Tooltip("Pieces are laid out within this fraction of the plate's inside radius.")]
    [SerializeField, Range(0.1f, 1f)] float spread = 0.7f;
    [Tooltip("Pieces in one layer of the spiral; more start a new layer on top.")]
    [SerializeField, Min(1)] int piecesPerLayer = 10;
    [SerializeField, Min(0f)] float layerHeight = 0.014f;
    [Tooltip("Pieces shrink to this when they land, so a whole order fits on the plate.")]
    [SerializeField, Range(0.2f, 1.5f)] float pieceScale = 0.85f;
    [Tooltip("Most pieces on the plate at once; the oldest are dropped past it.")]
    [SerializeField, Min(1)] int maxPieces = 30;

    [Header("Fresh plate")]
    [Tooltip("Seconds a fresh plate takes to pop into place.")]
    [SerializeField, Min(0f)] float popTime = 0.18f;
    [SerializeField] AudioClip placeClip;
    [SerializeField, Range(0f, 1f)] float placeVolume = 0.6f;

    class Piece { public Transform transform; public int ticketId; }
    readonly List<Piece> pieces = new();
    int nextSlot;                            // next spiral position on the current plate
    BowlMesh shape;                          // plate shape used for heights (the prefab's)
    AudioSource placeSource;
    Transform popping; float popStart;

    const float GoldenAngle = 137.50776f;

    public Transform Plate => plate;
    public GameObject PlatePrefab => platePrefab;

    protected override void Awake()
    {
        base.Awake();
        placeSource = FeedbackUtil.CreateSource(transform, "Plate sounds", false);
        if (platePrefab != null) shape = platePrefab.GetComponent<BowlMesh>();
        if (plate == null) PlacePlate(NewPlate(), false);
        else if (shape == null) shape = plate.GetComponent<BowlMesh>();
    }

    public Transform NewPlate() => platePrefab != null ? Instantiate(platePrefab).transform : null;

    // pieces of this order (or earlier ones not yet served) on the plate
    public int CountFor(Ticket ticket)
    {
        int count = 0;
        foreach (Piece p in pieces) if (p.transform != null && Belongs(p.ticketId, ticket)) count++;
        return count;
    }

    static bool Belongs(int ticketId, Ticket ticket) => ticket == null || ticketId <= ticket.id;

    // ---------- Landing ----------

    public override Vector3 ReserveLandingPoint(bool liquid)
    {
        int slot = nextSlot++;
        int layer = slot / piecesPerLayer, i = slot % piecesPerLayer;
        float radius = InsideRadius * spread * Mathf.Sqrt((i + 0.5f) / piecesPerLayer);
        float angle = (i * GoldenAngle + layer * 40f) * Mathf.Deg2Rad;
        var local = new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
        local.y = SurfaceAt(local, layer);
        return transform.TransformPoint(local);
    }

    protected override void OnLand(Transform piece, bool liquid)
    {
        if (liquid) { Destroy(piece.gameObject); return; } // no soup on plates

        // pieces belong to the station (never the plate, whose scale animates when it pops in); they move onto
        // the plate only when a waiter takes it
        piece.SetParent(transform, true);
        piece.localScale *= pieceScale;

        Vector3 local = transform.InverseTransformPoint(piece.position);
        int layer = Mathf.Min(pieces.Count / piecesPerLayer, 3);
        local.y = SurfaceAt(local, layer);
        CutPiece.Rest(piece, transform.TransformPoint(local), transform.up); // flat side down
        pieces.Add(new Piece { transform = piece, ticketId = CutPiece.TicketIdOf(piece) });

        while (pieces.Count > maxPieces)
        {
            if (pieces[0].transform != null) Destroy(pieces[0].transform.gameObject);
            pieces.RemoveAt(0);
        }
    }

    float InsideRadius => shape != null ? shape.RimRadius * 0.85f : 0.1f;
    float SurfaceAt(Vector3 local, int layer) =>
        (shape != null ? shape.InsideHeight(new Vector2(local.x, local.z).magnitude) : 0.01f) + layer * layerHeight;

    protected override Vector3 SplashPoint(Vector3 landedAt) => landedAt;

    // ---------- Serving ----------

    // lifts the plate off the station with this order's food on it (and any earlier leftovers); pieces for
    // later orders stay behind for the fresh plate. Null if there's no plate.
    public Transform TakePlate(Ticket ticket)
    {
        if (plate == null) return null;
        Transform taken = plate;
        plate = null;
        if (popping == taken) { popping = null; taken.localScale = Vector3.one; }

        for (int i = pieces.Count - 1; i >= 0; i--)
        {
            Piece p = pieces[i];
            if (p.transform == null) { pieces.RemoveAt(i); continue; }
            if (!Belongs(p.ticketId, ticket)) continue;            // stays for the next plate
            p.transform.SetParent(taken, true);                    // goes with the plate (full size by now)
            pieces.RemoveAt(i);
        }
        nextSlot = pieces.Count;
        return taken;
    }

    // puts a fresh plate on the station (it pops in under any pieces already waiting there)
    public void PlacePlate(Transform fresh, bool animate = true)
    {
        if (fresh == null) return;
        if (plate != null) { Destroy(fresh.gameObject); return; } // already has one

        plate = fresh;
        if (shape == null) shape = fresh.GetComponent<BowlMesh>();
        fresh.SetParent(transform, false);
        fresh.localPosition = Vector3.zero;
        fresh.localRotation = Quaternion.identity;
        fresh.localScale = Vector3.one;
        if (animate && popTime > 0f) { popping = fresh; popStart = Time.time; fresh.localScale = Vector3.one * 0.01f; }

        if (animate && placeClip != null)
        {
            placeSource.pitch = Random.Range(0.95f, 1.08f);
            placeSource.PlayOneShot(placeClip, placeVolume);
        }
    }

    void Update()
    {
        if (popping == null) return;
        float t = Mathf.Clamp01((Time.time - popStart) / popTime);
        // grows from nothing with a slight overshoot so it reads as a pop
        float s = t < 1f ? Mathf.Sin(t * Mathf.PI * 0.5f) * (1f + 0.15f * Mathf.Sin(t * Mathf.PI)) : 1f;
        popping.localScale = Vector3.one * Mathf.Max(0.01f, s);
        if (t >= 1f) popping = null;
    }

    public override void ClearContents()
    {
        foreach (Piece p in pieces) if (p.transform != null) Destroy(p.transform.gameObject);
        pieces.Clear();
        nextSlot = 0;
        if (plate == null) PlacePlate(NewPlate(), false);
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(1f, 0.6f, 0.1f);
        Gizmos.matrix = transform.localToWorldMatrix;
        float r = (platePrefab != null && platePrefab.TryGetComponent(out BowlMesh b) ? b.RimRadius * 0.85f : 0.1f) * spread;
        for (int i = 0; i < 32; i++)
        {
            float a0 = i / 32f * Mathf.PI * 2f, a1 = (i + 1) / 32f * Mathf.PI * 2f;
            Gizmos.DrawLine(new Vector3(Mathf.Cos(a0) * r, 0.005f, Mathf.Sin(a0) * r), new Vector3(Mathf.Cos(a1) * r, 0.005f, Mathf.Sin(a1) * r));
        }
    }
}
