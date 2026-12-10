using System;
using System.Collections.Generic;
using UnityEngine;
using Random = UnityEngine.Random;

// What's in the pot. Lives on the pot.
//   In:  chopped pieces swiped off the board (chop swipe left) land on the soup and float there, half under,
//        turning with the soup when the player stirs (they ride the swirl pivot).
//   Done: when a stir note is completed, that order's pieces swirl into the middle and sink into the soup
//        (with a golden ring and a gulp), a clear "it's cooked" signal. They're kept, hidden, for serving.
//        A missed stir sinks them too, quietly (no ring or gulp), and anything of an order still floating when
//        the order finishes sinks then, so nothing is left bobbing in the pot after its recipe is over.
//   Out: once a pot recipe is finished, a waiter collects: Scoop() flings a blob of soup and that order's
//        pieces (sunk or still floating) out of the pot into the waiter's bowl.
// The pot's contents are only visuals: nothing here affects stirring.
// Only so many pieces float at once; the oldest sink out of sight to make room.
public class PotContents : IngredientTarget
{
    [SerializeField] PotVolume pot;
    [Tooltip("Pivot at the soup surface that spins with stirring (the swirl). Floating pieces ride it.")]
    [SerializeField] Transform surface;

    [Header("Floating pieces")]
    [Tooltip("Pieces land within this fraction of the pot's radius from its middle.")]
    [SerializeField, Range(0.1f, 1f)] float landingSpread = 0.6f;
    [SerializeField, Min(1)] int maxPieces = 14;
    [Tooltip("Pieces shrink to this when they land (they look big next to the pot otherwise).")]
    [SerializeField, Range(0.2f, 1.5f)] float floatScale = 0.8f;
    [SerializeField, Min(0f)] float bobHeight = 0.003f;
    [SerializeField, Min(0f)] float bobSpeed = 2.5f;
    [SerializeField, Min(0.05f)] float sinkTime = 0.6f;

    [Header("Stir complete (pieces sink in)")]
    [SerializeField, Min(0.1f)] float absorbTime = 0.9f;
    [Tooltip("How far the pieces swirl around (degrees) as they're pulled into the middle.")]
    [SerializeField] float absorbSpin = 300f;
    [SerializeField, Min(0f)] float absorbDepth = 0.05f;
    [SerializeField] AudioClip absorbClip;
    [SerializeField, Range(0f, 1f)] float absorbVolume = 0.8f;
    [SerializeField] Color absorbRingColor = new(1f, 0.78f, 0.2f, 0.9f);
    [Tooltip("Size of the golden ring that spreads across the soup (meters).")]
    [SerializeField, Min(0.01f)] float absorbRingSize = 0.32f;
    [Tooltip("If the order's ingredients are still flying in when the stir completes, wait (at most this long) for them to land before they sink.")]
    [SerializeField, Min(0f)] float absorbWaitForLanding = 1.2f;

    [Header("Scooping (waiter)")]
    [SerializeField] Material soupMaterial;
    [SerializeField] Color soupTrailColor = new(1f, 0.55f, 0.2f);
    [SerializeField, Min(0.01f)] float blobSize = 0.06f;
    [Tooltip("How the soup and pieces hop into the waiter's bowl.")]
    [SerializeField] FlightSettings scoopFlight = new() { baseDuration = 0.22f, arcHeight = 0.08f, stagger = 0.03f };

    struct Floating { public Transform piece; public float baseY, phase; public int ticketId; }
    struct Sinking { public Transform piece; public float start; public Vector3 from, scale; }
    class Absorbed { public Transform piece; public int ticketId; public Vector3 scale, from; public float start, radius, angle; public bool done; }

    readonly List<Floating> floating = new();
    readonly List<Sinking> sinking = new();
    readonly List<Absorbed> absorbed = new(); // sinking in, or sunk and hidden, waiting to be served
    readonly List<(float time, Vector3 pos, float size)> rings = new();
    int inFlight;                 // pieces on their way into the pot
    int cookedUpTo = -1;          // orders (by ticket id) whose stir is over (hit or missed): their pieces sink in when they land
    Ticket absorbPending;         // stir over; waiting for the order's pieces to land
    bool absorbPendingBig;        // the stir was completed (golden ring and gulp) rather than missed
    float absorbRequested;

    // the waiter collected soup from the pot
    public event Action Scooped;
    // a solid piece landed in the soup (PotStirColor tints the soup toward its color)
    public event Action<Transform> PieceLanded;

    // the soup's current color (set by PotStirColor); scooped blobs take it on. Alpha 0 = keep the material's.
    public Color SoupTint { get; set; }

    public Vector3 Center => surface != null ? surface.position : pot.transform.position;
    public Vector3 Up => pot != null ? pot.Up : transform.up;
    float Radius => pot != null ? pot.Radius : 0.15f;
    public int PieceCount => floating.Count;

    // pieces of this order (or earlier ones not yet served) floating in the pot
    public int CountFor(Ticket ticket)
    {
        int count = 0;
        foreach (Floating f in floating) if (f.piece != null && Belongs(f.ticketId, ticket)) count++;
        foreach (Absorbed a in absorbed) if (a.piece != null && Belongs(a.ticketId, ticket)) count++;
        return count;
    }

    static bool Belongs(int ticketId, Ticket ticket) => ticket == null || ticketId <= ticket.id;

    protected override void OnEnable()
    {
        base.OnEnable();
        if (conductor != null)
        {
            conductor.NoteHit += OnNoteHit;
            conductor.NoteMissed += OnNoteMissed;
            conductor.TicketFinished += OnTicketFinished;
        }
    }

    protected override void OnDisable()
    {
        base.OnDisable();
        if (conductor != null)
        {
            conductor.NoteHit -= OnNoteHit;
            conductor.NoteMissed -= OnNoteMissed;
            conductor.TicketFinished -= OnTicketFinished;
        }
    }

    void OnNoteHit(Note note, double delta) => StirOver(note, true);
    void OnNoteMissed(Note note) => StirOver(note, false);

    // the stir is over either way: the order's pieces sink in (with a fanfare only if it was completed)
    void StirOver(Note note, bool completed)
    {
        if (note.type != ActionType.Stir || note.ticket == null) return;
        // a later stir of the same order still to come: keep the pieces floating for it
        foreach (Note n in note.ticket.notes)
            if (n != note && n.type == ActionType.Stir && !n.judged) return;

        if (absorbPending != null && absorbPending != note.ticket) Absorb(absorbPending, absorbPendingBig);
        cookedUpTo = Mathf.Max(cookedUpTo, note.ticket.id);
        absorbPending = note.ticket;
        absorbPendingBig = completed;
        absorbRequested = Time.time;
    }

    // the recipe is over: nothing of it should still be floating around
    void OnTicketFinished(Ticket ticket)
    {
        if (ticket == null) return;
        cookedUpTo = Mathf.Max(cookedUpTo, ticket.id);
        if (absorbPending != null && absorbPending.id <= ticket.id) return; // about to sink anyway
        AbsorbPieces(id => Belongs(id, ticket), 0f, false);
    }

    // ---------- In ----------

    public override Vector3 ReserveLandingPoint(bool liquid)
    {
        if (!liquid) inFlight++;
        Vector2 r = Random.insideUnitCircle * (Radius * landingSpread);
        Quaternion frame = Quaternion.FromToRotation(Vector3.up, Up);
        return Center + frame * new Vector3(r.x, 0f, r.y);
    }

    protected override void OnLand(Transform piece, bool liquid)
    {
        if (liquid)
        {
            Destroy(piece.gameObject); // soup into soup
            return;
        }

        inFlight = Mathf.Max(0, inFlight - 1);
        int ticketId = CutPiece.TicketIdOf(piece);
        Transform parent = surface != null ? surface : transform;
        piece.SetParent(parent, true);
        piece.localScale *= floatScale;

        Vector3 onSurface = Vector3.ProjectOnPlane(piece.position - Center, Up) + Center;
        CutPiece.Float(piece, onSurface, Up);

        floating.Add(new Floating
        {
            piece = piece,
            baseY = piece.localPosition.y,
            phase = Random.Range(0f, Mathf.PI * 2f),
            ticketId = ticketId,
        });

        PieceLanded?.Invoke(piece);

        // a straggler for an order whose stir is already over (and its big moment has passed): it sinks in on its own
        if (absorbPending == null && ticketId <= cookedUpTo && ticketId >= 0)
            AbsorbPieces(id => id == ticketId, 0.15f, false);

        while (floating.Count > maxPieces)
        {
            Sink(floating[0].piece);
            floating.RemoveAt(0);
        }
    }

    protected override Vector3 SplashPoint(Vector3 landedAt) => Vector3.ProjectOnPlane(landedAt - Center, Up) + Center;
    protected override Vector3 SplashNormal => Up;

    // ---------- Out ----------

    // a blob of soup and the order's floating pieces (and any earlier leftovers) hop into `into`.
    // Returns roughly how long until the last of it lands.
    public float Scoop(Ticket ticket, IngredientTarget into)
    {
        if (into == null) return 0f;

        Color trail = SoupTint.a > 0f ? new Color(SoupTint.r, SoupTint.g, SoupTint.b, 1f) : soupTrailColor;
        IngredientFlight.Launch(CreateBlob(Center + Up * 0.01f), into, true, 0f, trail, scoopFlight);

        int launched = 0;
        Scooped?.Invoke();

        // pieces that sank in when the stir was completed come back up and out
        for (int i = 0; i < absorbed.Count; i++)
        {
            Absorbed a = absorbed[i];
            if (a.piece == null || !Belongs(a.ticketId, ticket)) continue;
            Vector2 r = Random.insideUnitCircle * (Radius * 0.35f);
            a.piece.gameObject.SetActive(true);
            a.piece.position = Center + Quaternion.FromToRotation(Vector3.up, Up) * new Vector3(r.x, 0f, r.y);
            a.piece.localScale = a.scale / floatScale; // back to full size; the bowl scales it its own way
            IngredientFlight.Launch(a.piece, into, false, scoopFlight.stagger * ++launched, soupTrailColor, scoopFlight);
            absorbed.RemoveAt(i--);
        }

        for (int i = 0; i < floating.Count; i++)
        {
            Floating f = floating[i];
            if (f.piece == null || !Belongs(f.ticketId, ticket)) continue;
            f.piece.localScale /= floatScale; // back to full size; the bowl scales it its own way
            IngredientFlight.Launch(f.piece, into, false, scoopFlight.stagger * ++launched, soupTrailColor, scoopFlight);
            floating.RemoveAt(i--);
        }

        return scoopFlight.stagger * launched + scoopFlight.baseDuration + 0.15f;
    }

    Transform CreateBlob(Vector3 position)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.name = "Soup blob";
        Destroy(go.GetComponent<Collider>());
        var r = go.GetComponent<Renderer>();
        if (soupMaterial != null) r.sharedMaterial = soupMaterial;
        if (SoupTint.a > 0f)
        {
            var tint = new MaterialPropertyBlock();
            Color c = SoupTint;
            c.a = 1f;
            tint.SetColor("_BaseColor", c);
            tint.SetColor("_Color", c);
            r.SetPropertyBlock(tint);
        }
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        go.transform.SetPositionAndRotation(position, Quaternion.identity);
        go.transform.localScale = Vector3.one * blobSize;
        return go.transform;
    }

    // ---------- Stir complete ----------

    // the order's floating pieces (and any earlier leftovers) swirl into the middle and sink out of sight
    public void Absorb(Ticket ticket, bool big = true) => AbsorbPieces(id => Belongs(id, ticket), 0f, big);

    void AbsorbPieces(Predicate<int> which, float delay, bool big)
    {
        int count = 0;
        for (int i = floating.Count - 1; i >= 0; i--)
        {
            Floating f = floating[i];
            if (f.piece == null || !which(f.ticketId)) continue;
            Vector3 local = f.piece.localPosition;
            absorbed.Add(new Absorbed
            {
                piece = f.piece,
                ticketId = f.ticketId,
                scale = f.piece.localScale,
                from = local,
                start = Time.time + delay + count * 0.04f,
                radius = new Vector2(local.x, local.z).magnitude,
                angle = Mathf.Atan2(local.z, local.x) * Mathf.Rad2Deg,
            });
            floating.RemoveAt(i);
            count++;
        }

        if (!big)
        {
            if (count > 0) rings.Add((Time.time + delay + absorbTime * 0.6f, Center, absorbRingSize * 0.5f));
            return;
        }

        // a golden ring spreading out across the soup, then a second, as the soup "takes" the ingredients
        rings.Add((Time.time, Center, absorbRingSize));
        rings.Add((Time.time + absorbTime * 0.45f, Center, absorbRingSize * 0.7f));
        if (absorbClip != null)
        {
            FeedbackSource.pitch = Random.Range(0.92f, 1.02f);
            FeedbackSource.PlayOneShot(absorbClip, absorbVolume);
        }
    }

    void UpdateAbsorbing(float now)
    {
        for (int i = 0; i < absorbed.Count; i++)
        {
            Absorbed a = absorbed[i];
            if (a.done || a.piece == null) continue;
            float t = Mathf.Clamp01((now - a.start) / absorbTime);
            if (t <= 0f) continue;

            // a little hop up first, then pulled in on a tightening spiral as it sinks and shrinks
            float pull = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.15f, 1f, t));
            float hop = Mathf.Sin(Mathf.Clamp01(t / 0.25f) * Mathf.PI) * 0.012f;
            float angle = (a.angle + absorbSpin * pull) * Mathf.Deg2Rad;
            float radius = a.radius * (1f - pull);
            a.piece.localPosition = new Vector3(Mathf.Cos(angle) * radius, a.from.y + hop - absorbDepth * pull * pull, Mathf.Sin(angle) * radius);
            a.piece.localScale = a.scale * Mathf.Lerp(1.12f, 0.05f, pull);
            a.piece.Rotate(Vector3.up, 400f * Time.deltaTime, Space.World);

            if (t >= 1f)
            {
                a.done = true;
                a.piece.localScale = a.scale;
                a.piece.gameObject.SetActive(false); // sunk: kept for when the waiter serves it
            }
        }

        for (int i = rings.Count - 1; i >= 0; i--)
        {
            if (now < rings[i].time) continue;
            if (SplashMaterial != null) RingPulse.Spawn(SplashMaterial, rings[i].pos + Up * 0.003f, Up, absorbRingColor, rings[i].size, 0.6f);
            rings.RemoveAt(i);
        }
    }

    // ---------- Upkeep ----------

    void Update()
    {
        float now = Time.time;
        if (absorbPending != null && (inFlight == 0 || now - absorbRequested >= absorbWaitForLanding))
        {
            Ticket t = absorbPending;
            absorbPending = null;
            Absorb(t, absorbPendingBig);
        }
        UpdateAbsorbing(now);
        for (int i = floating.Count - 1; i >= 0; i--)
        {
            Floating f = floating[i];
            if (f.piece == null) { floating.RemoveAt(i); continue; }
            Vector3 p = f.piece.localPosition;
            p.y = f.baseY + Mathf.Sin(now * bobSpeed + f.phase) * bobHeight;
            f.piece.localPosition = p;
        }

        for (int i = sinking.Count - 1; i >= 0; i--)
        {
            Sinking s = sinking[i];
            float t = (now - s.start) / sinkTime;
            if (s.piece == null || t >= 1f)
            {
                if (s.piece != null) Destroy(s.piece.gameObject);
                sinking.RemoveAt(i);
                continue;
            }
            s.piece.localPosition = s.from - Vector3.up * (0.03f * t);
            s.piece.localScale = s.scale * (1f - t);
        }
    }

    void Sink(Transform piece)
    {
        if (piece == null) return;
        sinking.Add(new Sinking { piece = piece, start = Time.time, from = piece.localPosition, scale = piece.localScale });
    }

    public override void ClearContents()
    {
        foreach (Floating f in floating) if (f.piece != null) Destroy(f.piece.gameObject);
        foreach (Sinking s in sinking) if (s.piece != null) Destroy(s.piece.gameObject);
        foreach (Absorbed a in absorbed) if (a.piece != null) Destroy(a.piece.gameObject);
        floating.Clear();
        sinking.Clear();
        absorbed.Clear();
        rings.Clear();
        inFlight = 0;
        cookedUpTo = -1;
        absorbPending = null;
    }
}
