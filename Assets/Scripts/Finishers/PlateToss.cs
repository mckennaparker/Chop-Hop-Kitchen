using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

// The finish of a plated recipe, done with the tools in hand:
//   Flip:  flick the spoon up under (or through) the plate and it's tossed into the air, food and all. It hangs
//          there, spinning slowly and tilted toward the player.
//   Smack: swing the knife through the floating plate and it flies off to the waiter standing behind the
//          station, who catches it on their tray. That serves the order.
// Both are judged on the beat like any other step. A plate that isn't smacked in time drops back onto the station
// and the waiter fetches it the plain way (WaiterService does that). The F / G debug keys do the same moves.
//
// Put it on the plating station (next to PlatingStation).
public class PlateToss : MonoBehaviour
{
    [SerializeField] Conductor conductor;
    [SerializeField] PlatingStation plating;
    [SerializeField] WaiterService service;

    [Header("Tools")]
    [Tooltip("The bowl of the spoon: flicking it up under or through the plate tosses the plate.")]
    [SerializeField] Transform spoonTip;
    [Tooltip("The knife's edge: swinging it through the floating plate smacks it to the waiter.")]
    [SerializeField] Blade blade;

    [Header("Flip (spoon)")]
    [Tooltip("How far past the plate's rim (meters, sideways) the spoon can be and still toss it.")]
    [SerializeField, Min(0f)] float flipReach = 0.08f;
    [Tooltip("How far below / above the plate (meters) the spoon can be and still toss it.")]
    [SerializeField, Min(0f)] float flipBelow = 0.1f;
    [SerializeField, Min(0f)] float flipAbove = 0.14f;
    [Tooltip("Upward speed of the spoon (m/s) that tosses the plate.")]
    [SerializeField, Min(0.1f)] float flipSpeed = 0.6f;
    [Tooltip("How high the plate is tossed (meters above the station).")]
    [SerializeField, Min(0.05f)] float tossHeight = 0.36f;
    [Tooltip("Seconds the plate takes to rise to the top of its toss.")]
    [SerializeField, Min(0.05f)] float riseTime = 0.26f;
    [SerializeField, Min(0f)] float hoverBob = 0.015f;
    [Tooltip("Slow spin while floating (degrees per second).")]
    [SerializeField] float spinSpeed = 110f;
    [Tooltip("Floating plates tilt toward the player by this much, so the dish shows.")]
    [SerializeField, Range(0f, 45f)] float tilt = 20f;
    [Tooltip("A plate that floats this long without a smack drops back down anyway (seconds).")]
    [SerializeField, Min(0.5f)] float maxHover = 3f;

    [Header("Smack (knife)")]
    [Tooltip("How far past the plate's rim (meters) the knife's edge counts as hitting it.")]
    [SerializeField, Min(0f)] float smackReach = 0.07f;
    [Tooltip("Speed of the knife's edge (m/s, smoothed like the soup flick) that counts as a smack, not a touch.")]
    [SerializeField, Min(0.1f)] float smackSpeed = 1.2f;
    [Tooltip("...of which at least this fraction has to be heading into the plate (a swing at it, not the knife drifting past).")]
    [SerializeField, Range(0f, 1f)] float smackToward = 0.35f;
    [Tooltip("Seconds after a smack too early to count before the plate can be smacked again.")]
    [SerializeField, Min(0f)] float smackRetry = 0.25f;
    [Tooltip("Seconds the plate flies to the waiter, and how high it arcs (meters).")]
    [SerializeField, Min(0.1f)] float flightTime = 0.55f;
    [SerializeField, Min(0f)] float flightArc = 0.35f;
    [Tooltip("Seconds a missed plate takes to drop back onto the station.")]
    [SerializeField, Min(0.05f)] float fallTime = 0.28f;
    [Tooltip("Seconds to wait for the waiter to step up if the plate is smacked before they're there.")]
    [SerializeField, Min(0f)] float waitForWaiter = 3f;

    [Header("Cue")]
    [Tooltip("Ring that pulses on the plate on each beat before the flip (RingPulse material, e.g. Art/Chop/SpawnMarker).")]
    [SerializeField] Material ringMaterial;
    [SerializeField] Color flipCueColor = new(1f, 0.85f, 0.3f, 0.9f);
    [SerializeField] Color smackCueColor = new(1f, 0.45f, 0.25f, 0.9f);
    [SerializeField, Min(0.05f)] float cueSize = 0.36f;
    [Tooltip("Beats before the flip that the ring starts pulsing.")]
    [SerializeField, Min(0f)] float leadBeats = 2f;

    [Header("Feedback")]
    [Tooltip("Streak behind the flying plate (vertex-colored, e.g. Art/Swipe/SwipeTrail).")]
    [SerializeField] Material trailMaterial;
    [SerializeField] Color trailColor = new(1f, 0.8f, 0.3f);
    [SerializeField] AudioClip tossClip, smackClip, bonkClip;
    [SerializeField, Range(0f, 1f)] float volume = 0.85f;
    [SerializeField, Range(0f, 1f)] float flipHaptic = 0.5f;
    [SerializeField, Range(0f, 1f)] float smackHaptic = 1f;
    [SerializeField, Min(0f)] float hapticDuration = 0.12f;
    [SerializeField] bool showDebugLogs;

    enum State { None, Floating, Flying, Falling, Resting }

    State state;
    Transform dish;       // the tossed plate (with its food), no longer on the station
    Ticket dishTicket;
    float stateStart, spin, smackBlockedUntil;
    Vector3 home, fallFrom;   // where the plate sat on the station / where a missed one starts dropping from
    Quaternion homeRotation, fallFromRotation;
    TrailRenderer trail;
    AudioSource source;
    IXRSelectInteractable spoonGrab, knifeGrab;
    Vector3 prevSpoon, spoonVelocity, prevEdgeA, prevEdgeB, edgeA, edgeB, knifeVelocity;
    bool hasPrevSpoon, hasPrevEdge, hasEdge, knifeInside;
    bool smackArmed; // this float's smack watch has started: the knife's place at that moment is known
    long lastCueBeat = long.MinValue;
    readonly HashSet<Ticket> launched = new(), delivered = new();

    // ---------- For WaiterService ----------

    public bool Launched(Ticket ticket) => ticket != null && launched.Contains(ticket);   // smacked (flying or about to)
    public bool Delivered(Ticket ticket) => ticket != null && delivered.Contains(ticket); // landed on the waiter's tray

    // hands over this order's tossed plate if it wasn't smacked (still floating, dropping or back down); null if none
    public Transform Recover(Ticket ticket)
    {
        if (dish == null || dishTicket != ticket || state == State.Flying) return null;
        Transform d = dish;
        DropTrail();
        dish = null;
        dishTicket = null;
        state = State.None;
        return d;
    }

    // ---------- Setup ----------

    void Awake()
    {
        source = FeedbackUtil.CreateSource(transform, "Plate toss sounds", false);
        if (spoonTip != null) spoonGrab = spoonTip.GetComponentInParent<XRGrabInteractable>();
        if (blade != null) knifeGrab = blade.GetComponentInParent<XRGrabInteractable>();
    }

    void OnEnable()
    {
        if (conductor == null) return;
        conductor.NoteHit += OnNoteHit;
        conductor.NoteMissed += OnNoteMissed;
        conductor.SongStarted += ResetAll;
    }

    void OnDisable()
    {
        if (conductor == null) return;
        conductor.NoteHit -= OnNoteHit;
        conductor.NoteMissed -= OnNoteMissed;
        conductor.SongStarted -= ResetAll;
    }

    void ResetAll()
    {
        StopAllCoroutines();
        if (dish != null) Destroy(dish.gameObject);
        dish = null;
        dishTicket = null;
        trail = null;
        state = State.None;
        launched.Clear();
        delivered.Clear();
        lastCueBeat = long.MinValue;
    }

    // ---------- Judged moves ----------

    void OnNoteHit(Note note, double delta)
    {
        if (note.type == ActionType.Flip)
        {
            if (state == State.None) Toss(note.ticket);
        }
        else if (note.type == ActionType.Smack)
        {
            // (a smack with no plate in the air only happens from the debug key: toss it and send it at once)
            if (state == State.None) Toss(note.ticket);
            if (dish != null && dishTicket == note.ticket && state is State.Floating or State.Falling or State.Resting)
                Smack();
        }
    }

    void OnNoteMissed(Note note)
    {
        if (note.type == ActionType.Smack && dish != null && dishTicket == note.ticket && state == State.Floating)
            Fall();
    }

    void Toss(Ticket ticket)
    {
        if (plating == null || plating.Plate == null || ticket == null) return;
        dish = plating.TakePlate(ticket);
        if (dish == null) return;
        dishTicket = ticket;
        dish.SetParent(null, true);
        home = dish.position;
        homeRotation = dish.rotation;
        spin = 0f;
        knifeInside = false;
        smackArmed = false;
        smackBlockedUntil = 0f;
        SetState(State.Floating);
        Play(tossClip, Random.Range(0.95f, 1.1f));
        if (spoonGrab != null) GrabHaptics.Send(spoonGrab, flipHaptic, hapticDuration);
        if (showDebugLogs) Debug.Log($"[{conductor.SongTime:F2}s] Order #{ticket.id}: plate tossed", this);
    }

    void Smack()
    {
        Ticket ticket = dishTicket;
        launched.Add(ticket);
        SetState(State.Flying);
        Play(smackClip, Random.Range(0.95f, 1.08f));
        if (knifeGrab != null) GrabHaptics.Send(knifeGrab, smackHaptic, hapticDuration);
        if (trailMaterial != null && trail == null)
        {
            trail = FeedbackUtil.CreateTrail(dish, "Plate trail", trailMaterial, 0.12f, 0.25f);
            FeedbackUtil.SetTrailColor(trail, trailColor, 0.9f);
        }
        if (ringMaterial != null && Camera.main != null)
            RingPulse.Spawn(ringMaterial, dish.position, -Camera.main.transform.forward, smackCueColor, cueSize * 1.4f, 0.35f);
        plating.PlacePlate(plating.NewPlate()); // a fresh plate pops up while this one flies off
        if (showDebugLogs) Debug.Log($"[{conductor.SongTime:F2}s] Order #{ticket.id}: plate smacked to the waiter", this);
        StartCoroutine(Deliver(ticket, dish));
    }

    IEnumerator Deliver(Ticket ticket, Transform plate)
    {
        // the waiter should be standing ready; if they're still on their way the plate keeps floating until they are
        Waiter waiter = service != null ? service.Receiver(ticket) : null;
        for (float waited = 0f; waiter == null && waited < waitForWaiter && plate != null; waited += Time.deltaTime)
        {
            Hover(plate, Time.time - stateStart + riseTime);
            yield return null;
            waiter = service != null ? service.Receiver(ticket) : null;
        }
        if (plate == null) yield break;
        if (waiter == null)
        {
            // nobody to catch it: it sails off and is gone
            Destroy(plate.gameObject, 0.6f);
        }
        else
        {
            yield return waiter.Catch(plate, flightTime, flightArc);
        }
        if (trail != null) Destroy(trail.gameObject, trail.time);
        trail = null;
        delivered.Add(ticket);
        if (dish == plate) { dish = null; dishTicket = null; state = State.None; }
    }

    void Fall()
    {
        fallFrom = dish.position;
        fallFromRotation = dish.rotation;
        SetState(State.Falling);
    }

    void SetState(State s)
    {
        state = s;
        stateStart = Time.time;
    }

    // ---------- Frame ----------

    void Update()
    {
        TrackTools();
        switch (state)
        {
            case State.None: WatchForFlip(); break;
            case State.Floating:
                if (dish == null) { state = State.None; break; }
                float t = Time.time - stateStart;
                Hover(dish, t);
                if (t >= maxHover) Fall();
                // not while it's still shooting up: a plate rising onto a knife held in its way is no smack
                else if (t > riseTime * 0.8f) WatchForSmack();
                else smackArmed = false;
                break;
            case State.Falling:
                if (dish == null) { state = State.None; break; }
                float k = Mathf.Clamp01((Time.time - stateStart) / fallTime);
                dish.position = Vector3.Lerp(fallFrom, home, k * k);
                dish.rotation = Quaternion.Slerp(fallFromRotation, homeRotation, k);
                if (k >= 1f) { SetState(State.Resting); Play(bonkClip, 0.8f); }
                break;
        }
        Cue();

        // the knife is tracked every frame (not just while a plate floats), so a new plate never measures the
        // knife's speed or path against where it was during the last one
        prevEdgeA = edgeA;
        prevEdgeB = edgeB;
        hasPrevEdge = hasEdge;
    }

    // floating: rises with a slowing ease, then bobs; spins about its own up and tilts toward the player
    void Hover(Transform plate, float t)
    {
        float k = Mathf.Clamp01(t / riseTime);
        float rise = 1f - (1f - k) * (1f - k) * (1f - k);
        float bob = t > riseTime ? Mathf.Sin((t - riseTime) * 6f) * hoverBob : 0f;
        plate.position = home + Vector3.up * (tossHeight * rise + bob);

        spin += spinSpeed * Time.deltaTime;
        Vector3 toPlayer = Camera.main != null ? Camera.main.transform.position - home : -transform.forward;
        toPlayer.y = 0f;
        Vector3 axis = toPlayer.sqrMagnitude > 1e-4f ? Vector3.Cross(Vector3.up, toPlayer.normalized) : Vector3.right;
        plate.rotation = Quaternion.AngleAxis(tilt * rise, axis) * Quaternion.AngleAxis(spin, Vector3.up) * homeRotation;
    }

    void TrackTools()
    {
        float dt = Mathf.Max(Time.deltaTime, 1e-4f);
        if (spoonTip != null)
        {
            Vector3 p = spoonTip.position;
            if (hasPrevSpoon) spoonVelocity = Vector3.Lerp(spoonVelocity, (p - prevSpoon) / dt, 0.6f);
            prevSpoon = p;
            hasPrevSpoon = true;
        }

        hasEdge = blade != null && blade.EdgeBase != null && blade.EdgeTip != null;
        if (!hasEdge) { knifeVelocity = Vector3.zero; return; }
        edgeA = blade.EdgeBase.position;
        edgeB = blade.EdgeTip.position;
        if (hasPrevEdge)
            knifeVelocity = Vector3.Lerp(knifeVelocity, ((edgeA + edgeB) - (prevEdgeA + prevEdgeB)) * 0.5f / dt, 0.6f);
        else
            knifeVelocity = Vector3.zero;
    }

    // the spoon flicked up under / through the plate while a flip is due (or the flip was missed but the smack
    // is still to come)
    void WatchForFlip()
    {
        if (spoonTip == null || plating == null || plating.Plate == null || !conductor.IsPlaying) return;
        if (spoonGrab != null && !spoonGrab.isSelected) return;
        if (spoonVelocity.y < flipSpeed) return;

        Transform plate = plating.Plate;
        Vector3 local = plate.InverseTransformPoint(spoonTip.position);
        float rim = RimRadius(plate);
        if (new Vector2(local.x, local.z).magnitude > rim + flipReach || local.y < -flipBelow || local.y > flipAbove) return;

        Note flip = conductor.DueNote(ActionType.Flip);
        if (flip != null && flip.ticket != null && flip.ticket.serve == ServeKind.Plate)
        {
            if (!conductor.RegisterAction(ActionType.Flip)) Toss(flip.ticket); // hit: OnNoteHit tosses it
            return;
        }

        // the flip was missed but its smack is still coming: the plate can still go up, it just doesn't score
        double spb = conductor.Song.SecondsPerBeat;
        Note smack = conductor.PeekNext(n => n.type == ActionType.Smack, 2.0 * spb);
        if (smack != null && smack.ticket != null && smack.ticket.Next(ActionType.Flip) == null) Toss(smack.ticket);
    }

    // the knife swung into the floating plate: it has to come in from outside, fast, and heading at the plate.
    // A knife already where the plate ends up (or resting against it) does nothing until it's pulled out and
    // swung back in.
    void WatchForSmack()
    {
        if (!hasEdge || !hasPrevEdge || dish == null) return;

        Vector3 center = dish.position + dish.up * 0.01f;
        float reach = RimRadius(dish) + smackReach;

        bool touching = false;
        Vector3 contact = center;
        for (int i = 1; i <= 3 && !touching; i++) // a fast swing can cross the plate between frames
        {
            float s = i / 3f;
            contact = ClosestOnSegment(Vector3.Lerp(prevEdgeA, edgeA, s), Vector3.Lerp(prevEdgeB, edgeB, s), center);
            touching = (contact - center).sqrMagnitude <= reach * reach;
        }

        if (!smackArmed)
        {
            // first look at this plate: wherever the knife is now is the starting point, not a swing
            smackArmed = true;
            knifeInside = touching;
            return;
        }

        bool entered = touching && !knifeInside;
        knifeInside = touching;
        if (!entered || Time.time < smackBlockedUntil) return;
        if (knifeGrab != null && !knifeGrab.isSelected) return;

        // judged like the soup flick: the edge's smoothed speed, and how much of it is going at the plate
        Vector3 from = ClosestOnSegment(prevEdgeA, prevEdgeB, center);
        Vector3 toPlate = center - from;
        float speed = knifeVelocity.magnitude;
        float toward = toPlate.sqrMagnitude > 1e-6f ? Vector3.Dot(knifeVelocity, toPlate.normalized) : speed;
        if (speed < smackSpeed || toward < smackToward * speed)
        {
            if (showDebugLogs)
                Debug.Log($"[{conductor.SongTime:F2}s] Smack ignored: knife at {speed:F2} m/s (needs {smackSpeed:F2}), {(speed > 0f ? toward / speed : 0f):P0} toward the plate (needs {smackToward:P0})", this);
            return;
        }

        if (conductor.RegisterAction(ActionType.Smack)) return; // hit: OnNoteHit sends it

        // too early to count: a little bonk, try again
        smackBlockedUntil = Time.time + smackRetry;
        Play(bonkClip, 1.2f);
        if (knifeGrab != null) GrabHaptics.Send(knifeGrab, smackHaptic * 0.3f, 0.05f);
        spin += 60f;
    }

    // rings pulse on the plate on the beats leading up to the flip, and on the floating plate before the smack
    void Cue()
    {
        if (ringMaterial == null || conductor == null || !conductor.IsPlaying || conductor.Song == null) return;
        double spb = conductor.Song.SecondsPerBeat;
        double beat = conductor.VisualTime / spb;
        long whole = (long)System.Math.Floor(beat + 1e-4);
        if (whole == lastCueBeat) return;

        if (state == State.Floating && dish != null)
        {
            lastCueBeat = whole;
            Vector3 toPlayer = Camera.main != null ? (Camera.main.transform.position - dish.position).normalized : dish.up;
            RingPulse.Spawn(ringMaterial, dish.position, toPlayer, smackCueColor, cueSize, 0.4f);
            return;
        }
        if (state != State.None || plating == null || plating.Plate == null) return;
        Note flip = conductor.PeekNext(n => n.type == ActionType.Flip, leadBeats * spb + 0.01);
        if (flip == null || conductor.SongTime > flip.time + flip.lateWindow) return;
        lastCueBeat = whole;
        RingPulse.Spawn(ringMaterial, plating.Plate.position + plating.Plate.up * 0.01f, plating.Plate.up, flipCueColor, cueSize, 0.4f);
    }

    // ---------- Helpers ----------

    static float RimRadius(Transform plate) =>
        plate.TryGetComponent(out BowlMesh bowl) ? bowl.RimRadius * plate.lossyScale.x : 0.12f;

    static Vector3 ClosestOnSegment(Vector3 a, Vector3 b, Vector3 p)
    {
        Vector3 ab = b - a;
        float t = ab.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
        return a + ab * t;
    }

    void DropTrail()
    {
        if (trail != null) Destroy(trail.gameObject);
        trail = null;
    }

    void Play(AudioClip clip, float pitch)
    {
        if (clip == null || source == null) return;
        source.pitch = pitch;
        source.PlayOneShot(clip, volume);
    }
}
