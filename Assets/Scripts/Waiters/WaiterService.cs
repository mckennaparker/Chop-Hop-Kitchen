using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// Sends a little waiter out for every finished order (its last step judged). Waiters come out of the kitchen
// door in front of the player, hop over to a spot BEHIND the station (outside the counter, clear of the player's
// workspace), collect the food onto their tray, and hop off behind the player:
//   pot recipe (ends with a stir):           carries an empty bowl; the soup and that order's pieces are
//                                            flung out of the pot into it.
//   plated recipe (ends with a right swipe): the finished plate hops onto the tray and a fresh plate pops
//                                            onto the station.
// Recipes that end with a finishing move (a flick into the bowl, a smacked plate) get their waiter early: it
// comes out when the order shows up on the rail and stands ready behind the station, so the player has someone
// to send the food to. If the move is missed, the waiter collects the plain way once the order is over.
// Waiters never reach into a station. An order is served if its last step was hit, or if any of its
// ingredients made it to the pot / plate. Waiters for the same station take turns: a later one waits at its
// last path point until the spot is free.
public class WaiterService : MonoBehaviour
{
    [Serializable]
    public class Route
    {
        [Tooltip("Points walked through from the door to the stand point (the last one is where a waiter waits its turn).")]
        public Transform[] entry;
        [Tooltip("Where the waiter stands to collect, outside the counter and clear of the station.")]
        public Transform stand;
        [Tooltip("Points walked through after collecting; the waiter disappears at the last (behind the player).")]
        public Transform[] exit;

        [NonSerialized] public int issued, serving; // turn taking
    }

    [SerializeField] Conductor conductor;
    [SerializeField] Waiter waiterPrefab;
    [Tooltip("Where waiters come from. Without one they appear at the first entry point.")]
    [SerializeField] ServiceDoor door;

    [Header("Pot (soup)")]
    [SerializeField] PotContents pot;
    [SerializeField] SoupBowl bowlPrefab;
    [SerializeField] Route potRoute = new();

    [Header("Plating")]
    [SerializeField] PlatingStation plating;
    [SerializeField] Route plateRoute = new();

    [Header("Finishers")]
    [Tooltip("Catches smacked plates and hands back missed ones (on the plating station).")]
    [SerializeField] PlateToss plateToss;
    [Tooltip("Seconds a waiter waits after a missed finish before collecting anyway (lets a missed plate drop back down).")]
    [SerializeField, Min(0f)] float missPause = 0.45f;
    [Tooltip("Longest a waiter waits for a smacked plate to arrive (seconds).")]
    [SerializeField, Min(0.1f)] float deliveryTimeout = 2.5f;

    [Header("Timing")]
    [Tooltip("Seconds after the order's last step before the waiter sets off.")]
    [SerializeField, Min(0f)] float dispatchDelay = 0.1f;
    [Tooltip("Seconds between the door opening and the waiter stepping out.")]
    [SerializeField, Min(0f)] float doorLead = 0.2f;
    [Tooltip("Seconds the finished plate takes to hop onto the tray.")]
    [SerializeField, Min(0.05f)] float catchTime = 0.4f;
    [SerializeField, Min(0f)] float catchArc = 0.25f;
    [Tooltip("Pause after collecting, before hopping off (a little beat to see the food arrive).")]
    [SerializeField, Min(0f)] float collectedPause = 0.25f;

    [Header("Sound")]
    [Tooltip("Played when an order is done and a waiter is on the way (a service bell).")]
    [SerializeField] AudioClip orderUpClip;
    [SerializeField, Range(0f, 1f)] float orderUpVolume = 0.6f;

    [SerializeField] bool showDebugLogs;

    readonly List<Waiter> active = new();
    readonly HashSet<Ticket> dispatched = new();
    readonly Dictionary<Ticket, Waiter> ready = new(); // finisher orders: the waiter standing ready to receive
    readonly HashSet<Ticket> flicked = new();          // soup orders whose flick hit
    AudioSource bell;

    public int ActiveCount => active.Count;

    // the waiter standing ready behind the station for this order's finishing move; null until they're in place
    public Waiter Receiver(Ticket ticket) => ticket != null && ready.TryGetValue(ticket, out Waiter w) ? w : null;

    void Awake() => bell = FeedbackUtil.CreateSource(transform, "Order up", false, 0f);

    void OnEnable()
    {
        if (conductor == null) return;
        conductor.NoteHit += OnNoteHit;
        conductor.NoteMissed += OnNoteMissed;
        conductor.TicketQueued += OnTicketQueued;
        conductor.SongStarted += ResetAll;
    }

    void OnDisable()
    {
        if (conductor == null) return;
        conductor.NoteHit -= OnNoteHit;
        conductor.NoteMissed -= OnNoteMissed;
        conductor.TicketQueued -= OnTicketQueued;
        conductor.SongStarted -= ResetAll;
    }

    void OnNoteHit(Note note, double delta)
    {
        if (note.type == ActionType.Flick && note.ticket != null) flicked.Add(note.ticket);
        OnJudged(note);
    }

    // a finisher order: its waiter sets off now, to be standing ready by the finishing move
    void OnTicketQueued(Ticket ticket)
    {
        if (!ticket.HasFinisher || waiterPrefab == null || dispatched.Contains(ticket)) return;
        if (ticket.serve == ServeKind.Pot && pot != null && bowlPrefab != null)
        {
            dispatched.Add(ticket);
            StartCoroutine(FinishSoup(ticket));
        }
        else if (ticket.serve == ServeKind.Plate && plating != null)
        {
            dispatched.Add(ticket);
            StartCoroutine(FinishPlate(ticket));
        }
    }
    void OnNoteMissed(Note note) => OnJudged(note);

    void OnJudged(Note note)
    {
        Ticket ticket = note.ticket;
        if (ticket == null || !ticket.IsFinished || !dispatched.Add(ticket)) return;

        bool finalHit = ticket.finalNote != null && ticket.finalNote.result != Judgement.Miss;
        switch (ticket.serve)
        {
            case ServeKind.Pot when pot != null && bowlPrefab != null && (finalHit || pot.CountFor(ticket) > 0):
                Dispatch(ServeSoup(ticket), ticket, "soup");
                break;
            case ServeKind.Plate when plating != null && (finalHit || plating.CountFor(ticket) > 0):
                Dispatch(ServePlate(ticket), ticket, "plate");
                break;
            default:
                if (showDebugLogs) Debug.Log($"[{conductor.SongTime:F2}s] Order #{ticket.id} {ticket.recipe.name}: nothing to serve", this);
                break;
        }
    }

    void Dispatch(IEnumerator routine, Ticket ticket, string what)
    {
        if (waiterPrefab == null) return;
        if (orderUpClip != null) bell.PlayOneShot(orderUpClip, orderUpVolume);
        if (showDebugLogs) Debug.Log($"[{conductor.SongTime:F2}s] Order #{ticket.id} {ticket.recipe.name} done: waiter coming for the {what}", this);
        StartCoroutine(routine);
    }

    // ---------- Soup ----------

    IEnumerator ServeSoup(Ticket ticket)
    {
        Route route = potRoute;
        int turn = route.issued++;
        yield return new WaitForSeconds(dispatchDelay);

        Waiter waiter = Spawn(route);
        if (waiter == null) { route.serving++; yield break; }
        SoupBowl bowl = Instantiate(bowlPrefab);
        waiter.PlaceOnTray(bowl.transform);

        yield return Approach(waiter, route, turn, pot.Center);

        // the soup and the order's pieces are flung from the pot into the bowl on the tray
        int pieces = pot.CountFor(ticket);
        float landing = pot.Scoop(ticket, bowl);
        if (showDebugLogs) Debug.Log($"[{conductor.SongTime:F2}s] Order #{ticket.id}: waiter collected soup with {pieces} pieces", this);
        yield return new WaitForSeconds(landing);
        waiter.Bump();
        yield return new WaitForSeconds(collectedPause);

        yield return Leave(waiter, route);
    }

    // finisher: stands ready with a bowl until the flick, then the soup is flung into it
    IEnumerator FinishSoup(Ticket ticket)
    {
        Route route = potRoute;
        int turn = route.issued++;
        Waiter waiter = Spawn(route);
        if (waiter == null) { route.serving++; yield break; }
        SoupBowl bowl = Instantiate(bowlPrefab);
        waiter.PlaceOnTray(bowl.transform);

        yield return Approach(waiter, route, turn, pot.Center);
        ready[ticket] = waiter;
        while (!flicked.Contains(ticket) && !ticket.IsFinished) yield return null;

        int pieces = pot.CountFor(ticket);
        if (flicked.Contains(ticket))
        {
            if (orderUpClip != null) bell.PlayOneShot(orderUpClip, orderUpVolume);
            float landing = pot.Scoop(ticket, bowl);
            if (showDebugLogs) Debug.Log($"[{conductor.SongTime:F2}s] Order #{ticket.id}: soup flicked into the bowl with {pieces} pieces", this);
            yield return new WaitForSeconds(landing);
            waiter.Bump();
        }
        else if (pieces > 0)
        {
            yield return new WaitForSeconds(missPause);
            float landing = pot.Scoop(ticket, bowl);
            if (showDebugLogs) Debug.Log($"[{conductor.SongTime:F2}s] Order #{ticket.id}: flick missed, waiter scooped soup with {pieces} pieces", this);
            yield return new WaitForSeconds(landing);
            waiter.Bump();
        }
        else if (showDebugLogs) Debug.Log($"[{conductor.SongTime:F2}s] Order #{ticket.id}: nothing to serve, waiter leaves empty-handed", this);

        yield return new WaitForSeconds(collectedPause);
        ready.Remove(ticket);
        yield return Leave(waiter, route);
    }

    // ---------- Plate ----------

    // finisher: stands ready until the plate is smacked over (PlateToss flies it onto the tray)
    IEnumerator FinishPlate(Ticket ticket)
    {
        Route route = plateRoute;
        int turn = route.issued++;
        Waiter waiter = Spawn(route);
        if (waiter == null) { route.serving++; yield break; }

        yield return Approach(waiter, route, turn, plating.transform.position);
        ready[ticket] = waiter;
        bool Smacked() => plateToss != null && plateToss.Launched(ticket);
        while (!ticket.IsFinished && !Smacked()) yield return null;

        if (Smacked())
        {
            for (float t = 0f; !plateToss.Delivered(ticket) && t < deliveryTimeout; t += Time.deltaTime) yield return null;
            if (orderUpClip != null) bell.PlayOneShot(orderUpClip, orderUpVolume);
            if (showDebugLogs) Debug.Log($"[{conductor.SongTime:F2}s] Order #{ticket.id}: smacked plate caught", this);
        }
        else
        {
            // missed: let a tossed plate drop back down, then collect it (or the plate still on the station)
            yield return new WaitForSeconds(missPause);
            Transform dish = plateToss != null ? plateToss.Recover(ticket) : null;
            int pieces = plating.CountFor(ticket);
            if (dish == null && pieces > 0) dish = plating.TakePlate(ticket);
            if (showDebugLogs) Debug.Log($"[{conductor.SongTime:F2}s] Order #{ticket.id}: finish missed, waiter {(dish != null ? "collects the plate" : "leaves empty-handed")}", this);
            if (dish != null) yield return waiter.Catch(dish, catchTime, catchArc);
            plating.PlacePlate(plating.NewPlate());
        }

        yield return new WaitForSeconds(collectedPause);
        ready.Remove(ticket);
        yield return Leave(waiter, route);
    }


    IEnumerator ServePlate(Ticket ticket)
    {
        Route route = plateRoute;
        int turn = route.issued++;
        yield return new WaitForSeconds(dispatchDelay);

        Waiter waiter = Spawn(route);
        if (waiter == null) { route.serving++; yield break; }

        yield return Approach(waiter, route, turn, plating.transform.position);

        // the dish hops onto the tray and a fresh plate pops into its place
        int pieces = plating.CountFor(ticket);
        Transform dish = plating.TakePlate(ticket);
        if (showDebugLogs) Debug.Log($"[{conductor.SongTime:F2}s] Order #{ticket.id}: waiter collected the plate with {pieces} pieces", this);
        if (dish != null) yield return waiter.Catch(dish, catchTime, catchArc);
        plating.PlacePlate(plating.NewPlate());
        yield return new WaitForSeconds(collectedPause);

        yield return Leave(waiter, route);
    }

    // ---------- Walking ----------

    Waiter Spawn(Route route)
    {
        if (route.stand == null) { Debug.LogWarning("WaiterService: route has no stand point", this); return null; }

        Vector3 start, facing;
        if (door != null)
        {
            start = door.SpawnPoint;
            facing = door.transform.forward;
            door.Open();
        }
        else
        {
            start = route.entry != null && route.entry.Length > 0 && route.entry[0] != null ? route.entry[0].position : route.stand.position;
            facing = route.stand.position - start;
        }
        start.y = 0f;
        facing.y = 0f;
        Waiter waiter = Instantiate(waiterPrefab, start, facing.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(facing) : Quaternion.identity);
        active.Add(waiter);
        return waiter;
    }

    // out of the door, along the entry points, waits its turn at the last one, steps up and faces the station
    IEnumerator Approach(Waiter waiter, Route route, int turn, Vector3 station)
    {
        if (door != null)
        {
            yield return new WaitForSeconds(doorLead); // let the door swing open first
            yield return waiter.Walk(new[] { door.Doorstep });
        }
        yield return waiter.Walk(Points(route.entry, door != null ? 0 : 1));
        while (route.serving != turn) yield return null;
        yield return waiter.Walk(new[] { route.stand.position });
        yield return waiter.Face(station);
    }

    IEnumerator Leave(Waiter waiter, Route route)
    {
        route.serving++; // the next waiter can step up
        yield return waiter.Walk(Points(route.exit, 0));
        active.Remove(waiter);
        Destroy(waiter.gameObject); // takes whatever it carries with it
    }

    static List<Vector3> Points(Transform[] points, int from)
    {
        var list = new List<Vector3>();
        if (points == null) return list;
        for (int i = from; i < points.Length; i++) if (points[i] != null) list.Add(points[i].position);
        return list;
    }

    void ResetAll()
    {
        StopAllCoroutines();
        foreach (Waiter w in active) if (w != null) Destroy(w.gameObject);
        active.Clear();
        dispatched.Clear();
        ready.Clear();
        flicked.Clear();
        potRoute.issued = potRoute.serving = 0;
        plateRoute.issued = plateRoute.serving = 0;
    }

    void OnDrawGizmos()
    {
        Vector3? from = door != null ? door.Doorstep : null;
        DrawRoute(potRoute, from, new Color(1f, 0.55f, 0.2f));
        DrawRoute(plateRoute, from, new Color(0.4f, 0.7f, 1f));
    }

    static void DrawRoute(Route route, Vector3? from, Color color)
    {
        if (route == null || route.stand == null) return;
        Gizmos.color = color;
        DrawPath(route.entry, from, route.stand.position);
        DrawPath(route.exit, route.stand.position, null);
        Gizmos.DrawWireSphere(route.stand.position + Vector3.up * 0.05f, 0.18f);
    }

    static void DrawPath(Transform[] points, Vector3? first, Vector3? last)
    {
        Vector3? prev = first;
        if (points != null)
            foreach (Transform t in points)
            {
                if (t == null) continue;
                if (prev.HasValue) Gizmos.DrawLine(prev.Value, t.position);
                prev = t.position;
            }
        if (prev.HasValue && last.HasValue) Gizmos.DrawLine(prev.Value, last.Value);
    }
}
