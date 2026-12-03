using System.Collections.Generic;
using UnityEngine;

// Puts the cuttables for each order on the cutting board, timed by the song:
//   1. a few beats ahead, a marker appears on the board where each cuttable will go (ticket color, pulsing
//      on the beat), so the player can see what's coming while finishing the previous order;
//   2. shortly before the order's first chop, the real cuttables pop in on top of their markers;
//   3. a chop swipe that hits its note flings the order's cut pieces off the board along an arc: left into
//      the pot (to be stirred), right onto the plate at the plating station;
//   4. after the order is finished, its leftovers are cleared.
// One slot per chop note, by its beat within the measure, across the board from right to left.
public class CuttingStation : MonoBehaviour
{
    [SerializeField] Conductor conductor;
    [SerializeField] GameObject cuttableObject;   // must have a Cuttable
    [SerializeField] GameObject cuttingBoard;

    [Header("Timing")]
    [Tooltip("Beats before an order's first chop that its cuttables appear.")]
    [SerializeField, Min(0f)] float spawnLeadBeats = 1.5f;
    [Tooltip("Beats before the cuttables appear that markers show where they'll be.")]
    [SerializeField, Min(0f)] float previewLeadBeats = 4f;
    [Tooltip("Cuttables always appear at least this many seconds before the first chop, even if the previous order's last chop is close.")]
    [SerializeField, Min(0f)] float minSpawnLeadSeconds = 0.3f;
    [Tooltip("Seconds a finished order's cuttables stay on the board.")]
    [SerializeField, Min(0f)] float clearDelay = 0.5f;
    [Tooltip("Seconds the pop-in (grow from nothing) takes.")]
    [SerializeField, Min(0f)] float popInTime = 0.12f;

    [Header("Spawn markers")]
    [Tooltip("Transparent material for the markers (e.g. Art/Chop/SpawnMarker). Empty = no markers.")]
    [SerializeField] Material markerMaterial;
    [Tooltip("Marker diameter as a multiple of the cuttable's.")]
    [SerializeField, Min(0.1f)] float markerSize = 1.4f;
    [SerializeField, Range(0f, 1f)] float markerAlpha = 0.75f;
    [Tooltip("How much the markers pulse on each beat (0 = steady).")]
    [SerializeField, Range(0f, 1f)] float markerBeatPulse = 0.35f;

    [Header("Chop swipe")]
    [Tooltip("Where a chop swipe to the left sends the cut pieces (the pot).")]
    [SerializeField] IngredientTarget leftTarget;
    [Tooltip("Where a chop swipe to the right sends the cut pieces (the plate at the plating station).")]
    [SerializeField] IngredientTarget rightTarget;
    [SerializeField] FlightSettings flight = new();

    [Header("Pooling")]
    [SerializeField] int prewarmCount = 8;     // at least the most cuttables any ticket needs

    [Header("Ticket colors")]
    [Tooltip("Hue range (0-1) that ticket colors avoid, e.g. the green used as the cutting indicator")]
    [SerializeField] Vector2 reservedHueRange = new Vector2(0.22f, 0.45f);

    const int BeatsPerMeasure = 8;
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");

    float boardLength;
    Vector3 rightMostStart;   // center height of a cuttable resting on the board, at the board's right end
    float boardTopY;
    Vector3 cuttableScale;

    int nextTicket;                                         // next ticket (in Song.tickets) to get cuttables
    readonly Dictionary<Ticket, List<Cuttable>> cuttablesByTicket = new();
    readonly Dictionary<Ticket, List<Renderer>> markersByTicket = new();
    readonly Dictionary<Ticket, float> clearAt = new();     // Time.time at which to clear a finished ticket
    readonly List<(Cuttable c, float start)> popping = new();

    // Pools
    readonly Stack<Cuttable> pool = new();
    readonly Stack<Renderer> markerPool = new();
    readonly Stack<List<Cuttable>> listPool = new();
    readonly Stack<List<Renderer>> markerListPool = new();
    readonly List<Ticket> scratchTickets = new();
    readonly List<Note> scratchNotes = new();
    MaterialPropertyBlock block;

    void OnEnable()
    {
        if (conductor == null) return;
        conductor.SongStarted += OnSongStarted;
        conductor.TicketFinished += OnTicketFinished;
        conductor.NoteHit += OnNoteHit;
    }

    void OnDisable()
    {
        if (conductor == null) return;
        conductor.SongStarted -= OnSongStarted;
        conductor.TicketFinished -= OnTicketFinished;
        conductor.NoteHit -= OnNoteHit;
    }

    void Awake()
    {
        block = new MaterialPropertyBlock();

        if (cuttableObject == null || cuttableObject.GetComponent<Cuttable>() == null)
            Debug.LogError("CuttingStation: cuttableObject needs a Cuttable component.", this);
        cuttableScale = cuttableObject != null ? cuttableObject.transform.localScale : Vector3.one;

        if (cuttingBoard != null)
        {
            Transform b = cuttingBoard.transform;
            boardLength = b.localScale.x;
            boardTopY = b.position.y + b.localScale.y * 0.5f;

            rightMostStart = b.position;
            rightMostStart.x = b.position.x + b.localScale.x * 0.5f;
            rightMostStart.y = boardTopY + cuttableScale.y * 0.5f;
        }

        // Pay the Instantiate cost at load time, not mid-song
        for (int i = 0; i < prewarmCount; i++)
        {
            var c = CreateCuttable();
            c.gameObject.SetActive(false);
            pool.Push(c);
            if (markerMaterial != null) markerPool.Push(CreateMarker());
        }
    }

    // ---------- Schedule ----------

    void OnSongStarted()
    {
        scratchTickets.Clear();
        scratchTickets.AddRange(cuttablesByTicket.Keys);
        foreach (var t in markersByTicket.Keys) if (!scratchTickets.Contains(t)) scratchTickets.Add(t);
        foreach (var t in scratchTickets) ClearTicket(t);
        clearAt.Clear();

        // a debug start beat marks earlier tickets Done before this fires; skip them
        nextTicket = 0;
        var tickets = conductor.Song.tickets;
        while (nextTicket < tickets.Count && tickets[nextTicket].state == TicketState.Done) nextTicket++;
    }

    void OnTicketFinished(Ticket ticket)
    {
        if (ticket != null && (cuttablesByTicket.ContainsKey(ticket) || markersByTicket.ContainsKey(ticket)))
            clearAt[ticket] = Time.time + clearDelay;
    }

    void Update()
    {
        UpdatePopIn();
        UpdateClears();

        if (conductor == null || conductor.Song == null || !conductor.IsPlaying) return;

        var tickets = conductor.Song.tickets;
        double now = conductor.SongTime;
        double spb = conductor.Song.SecondsPerBeat;

        while (nextTicket < tickets.Count)
        {
            Ticket ticket = tickets[nextTicket];
            if (!TryGetChopTimes(ticket, out double firstChop, out _))
            {
                nextTicket++; // nothing to cut in this order
                continue;
            }

            double spawnTime = SpawnTime(nextTicket, firstChop, spb);
            if (now < spawnTime - previewLeadBeats * spb) break; // too early even for markers

            if (!markersByTicket.ContainsKey(ticket)) ShowMarkers(ticket);
            if (now < spawnTime) break;

            SpawnCuttables(ticket);
            nextTicket++;
        }

        UpdateMarkers(now, spb);
    }

    // spawnLeadBeats before the first chop, but not while the previous order's chops or chop swipe are still
    // due (spawning clears the board), and never later than minSpawnLeadSeconds before the first chop
    double SpawnTime(int ticketIndex, double firstChop, double spb)
    {
        double time = firstChop - spawnLeadBeats * spb;

        for (int i = ticketIndex - 1; i >= 0; i--)
        {
            if (!TryGetChopTimes(conductor.Song.tickets[i], out _, out double previousLastBoardAction)) continue;
            time = System.Math.Max(time, previousLastBoardAction + 0.15);
            break;
        }

        return System.Math.Min(time, firstChop - minSpawnLeadSeconds);
    }

    // first chop, and last action on the board (chop or chop swipe); false if the order has no chops
    static bool TryGetChopTimes(Ticket ticket, out double firstChop, out double lastBoardAction)
    {
        firstChop = double.MaxValue;
        lastBoardAction = double.MinValue;
        foreach (Note n in ticket.notes)
        {
            if (n.type == ActionType.Chop && n.time < firstChop) firstChop = n.time;
            // a swipe can come well after its beat (it has a wide window): the board stays until it's closed
            double until = n.type == ActionType.ChopSwipe ? n.time + n.lateWindow : n.time;
            if ((n.type is ActionType.Chop or ActionType.ChopSwipe) && until > lastBoardAction) lastBoardAction = until;
        }
        return firstChop != double.MaxValue;
    }

    // ---------- Chop swipe ----------

    readonly List<Transform> scratchPieces = new();

    void OnNoteHit(Note note, double delta)
    {
        if (note.type == ActionType.ChopSwipe) Fling(note.ticket, note.direction);
    }

    // sends the order's cut pieces to the swipe's target, leading pieces (furthest along the swipe) first
    public void Fling(Ticket ticket, SwipeDirection direction)
    {
        IngredientTarget target = direction == SwipeDirection.Left ? leftTarget
                                : direction == SwipeDirection.Right ? rightTarget : null;
        if (target == null)
        {
            Debug.LogWarning($"CuttingStation: no target for a chop swipe to the {direction}", this);
            return;
        }
        if (ticket == null || !cuttablesByTicket.TryGetValue(ticket, out var cuttables)) return;

        scratchPieces.Clear();
        foreach (Cuttable c in cuttables) if (c != null) c.TakeHalves(scratchPieces);
        if (scratchPieces.Count == 0) return;

        Vector3 along = cuttingBoard != null ? cuttingBoard.transform.right : Vector3.right;
        if (direction == SwipeDirection.Left) along = -along;
        scratchPieces.Sort((a, b) => Vector3.Dot(b.position, along).CompareTo(Vector3.Dot(a.position, along)));

        Color color = GetTicketColor(ticket);
        for (int i = 0; i < scratchPieces.Count; i++)
        {
            if (scratchPieces[i].TryGetComponent(out CutPiece cut)) cut.ticket = ticket; // so the right waiter serves it
            IngredientFlight.Launch(scratchPieces[i], target, false, flight.stagger * i, color, flight);
        }
        scratchPieces.Clear();
    }

    // ---------- Markers ----------

    void ShowMarkers(Ticket ticket)
    {
        if (markerMaterial == null) return;

        var list = markerListPool.Count > 0 ? markerListPool.Pop() : new List<Renderer>();
        float size = Mathf.Max(cuttableScale.x, cuttableScale.z) * markerSize;

        foreach (Note note in ChopNotes(ticket))
        {
            Renderer marker = markerPool.Count > 0 ? markerPool.Pop() : CreateMarker();
            Vector3 pos = SlotPosition(note);
            pos.y = boardTopY + 0.002f; // just above the board, under the cuttable
            marker.transform.SetPositionAndRotation(pos, Quaternion.Euler(90f, 0f, 0f));
            marker.transform.localScale = new Vector3(size, size, 1f);
            marker.gameObject.SetActive(true);
            list.Add(marker);
        }

        markersByTicket[ticket] = list;
    }

    void UpdateMarkers(double now, double spb)
    {
        if (markersByTicket.Count == 0) return;

        // pulse on every beat: bright on the beat, fading through it
        float beatPhase = (float)(now / spb - System.Math.Floor(now / spb));
        float pulse = 1f - markerBeatPulse * beatPhase;

        foreach (var (ticket, markers) in markersByTicket)
        {
            Color c = GetTicketColor(ticket);
            c.a = markerAlpha * pulse;
            block.SetColor(BaseColorId, c);
            block.SetColor(ColorId, c);
            foreach (Renderer m in markers) m.SetPropertyBlock(block);
        }
    }

    Renderer CreateMarker()
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        go.name = "CuttableSpawnMarker";
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(transform, true);
        var r = go.GetComponent<Renderer>();
        r.sharedMaterial = markerMaterial;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        go.SetActive(false);
        return r;
    }

    void HideMarkers(Ticket ticket)
    {
        if (!markersByTicket.TryGetValue(ticket, out var list)) return;
        foreach (Renderer m in list)
        {
            if (m == null) continue;
            m.gameObject.SetActive(false);
            markerPool.Push(m);
        }
        list.Clear();
        markerListPool.Push(list);
        markersByTicket.Remove(ticket);
    }

    // ---------- Cuttables ----------

    Cuttable CreateCuttable() => Instantiate(cuttableObject).GetComponent<Cuttable>();

    Cuttable GetCuttable(Vector3 pos, Color color)
    {
        Cuttable c = pool.Count > 0 ? pool.Pop() : CreateCuttable();
        c.transform.SetPositionAndRotation(pos, Quaternion.identity);
        c.transform.localScale = popInTime > 0f ? cuttableScale * 0.01f : cuttableScale;
        c.Prepare(color);                 // resets cut state and color
        c.gameObject.SetActive(true);
        if (popInTime > 0f) popping.Add((c, Time.time));
        return c;
    }

    void ReleaseCuttable(Cuttable c)
    {
        c.HideHalves();
        c.transform.localScale = cuttableScale;
        c.gameObject.SetActive(false);
        pool.Push(c);
    }

    void SpawnCuttables(Ticket ticket)
    {
#if UNITY_EDITOR
        Debug.Log($"Now cooking #{ticket.id} {ticket.recipe.name}, first step at {ticket.startTime:F2}s");
#endif
        // the board is cleared for the new order: earlier cuttables (and markers) go
        scratchTickets.Clear();
        scratchTickets.AddRange(cuttablesByTicket.Keys);
        foreach (var t in markersByTicket.Keys) if (t != ticket && !scratchTickets.Contains(t)) scratchTickets.Add(t);
        foreach (var t in scratchTickets) ClearTicket(t);

        HideMarkers(ticket); // the cuttables take their place

        var list = listPool.Count > 0 ? listPool.Pop() : new List<Cuttable>();
        Color ticketColor = GetTicketColor(ticket);
        foreach (Note note in ChopNotes(ticket))
            list.Add(GetCuttable(SlotPosition(note), ticketColor));

        cuttablesByTicket[ticket] = list;
    }

    void UpdatePopIn()
    {
        for (int i = popping.Count - 1; i >= 0; i--)
        {
            var (c, start) = popping[i];
            float t = popInTime > 0f ? Mathf.Clamp01((Time.time - start) / popInTime) : 1f;
            if (c == null || !c.gameObject.activeSelf) { popping.RemoveAt(i); continue; }

            // slight overshoot so it reads as a pop
            float s = t < 1f ? Mathf.Sin(t * Mathf.PI * 0.5f) * (1f + 0.15f * Mathf.Sin(t * Mathf.PI)) : 1f;
            c.transform.localScale = cuttableScale * Mathf.Max(0.01f, s);
            if (t >= 1f) popping.RemoveAt(i);
        }
    }

    void UpdateClears()
    {
        if (clearAt.Count == 0) return;
        scratchTickets.Clear();
        foreach (var (ticket, time) in clearAt)
            if (Time.time >= time) scratchTickets.Add(ticket);
        foreach (var t in scratchTickets) ClearTicket(t);
    }

    void ClearTicket(Ticket ticket)
    {
        if (ticket == null) return;
        clearAt.Remove(ticket);
        HideMarkers(ticket);

        if (!cuttablesByTicket.TryGetValue(ticket, out var list)) return;
        foreach (Cuttable c in list)
            if (c != null) ReleaseCuttable(c);
        list.Clear();
        listPool.Push(list);
        cuttablesByTicket.Remove(ticket);
    }

    // ---------- Layout ----------

    List<Note> ChopNotes(Ticket ticket)
    {
        scratchNotes.Clear();
        foreach (Note note in ticket.notes)
            if (note != null && note.type == ActionType.Chop) scratchNotes.Add(note);
        return scratchNotes;
    }

    // Slot 1..8 across the board by beat within the measure, so no cuttable sits on the edge
    Vector3 SlotPosition(Note note)
    {
        float delta = boardLength / (BeatsPerMeasure + 1f);
        float slot = Mathf.Repeat((float)note.beat, BeatsPerMeasure) + 1f;
        Vector3 pos = rightMostStart;
        pos.x -= delta * slot;
        return pos;
    }

    // Golden-ratio hue spacing, skipping the reserved band (e.g. green = cutting indicator)
    Color GetTicketColor(Ticket ticket)
    {
        float lo = reservedHueRange.x, hi = reservedHueRange.y;
        float band = Mathf.Max(0f, hi - lo);

        float h = Mathf.Repeat(ticket.id * 0.61803398875f, 1f) * (1f - band);
        if (h >= lo) h += band;

        return Color.HSVToRGB(h, 0.75f, 1f);
    }
}
