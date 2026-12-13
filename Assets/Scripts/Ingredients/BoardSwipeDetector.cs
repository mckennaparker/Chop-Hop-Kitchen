using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

// Chop swipe: the player sweeps the knife across the cutting board to push the pieces off to their station.
//
// A swipe is a sweep of the knife across the board, low over it:
//   - Only while a swipe is due: from when the order's chopping is done until the next order's swipe (the
//     Conductor's window). Before that nothing is detected, so moving the knife between cuts never counts.
//   - Toward the station: moving the other way (a wind-up) is ignored and the sweep is measured from where
//     the knife turns around. (Any Direction lets a sweep either way count; the pieces still go to their station.)
//   - Low over the board: the knife's lowest point is within Sweep Height of the board's top (it doesn't
//     need to touch it) and over the board, give or take Sweep Margin.
//   - Far enough and fast: once the knife has traveled Sweep Distance toward the station in one go AND is
//     moving toward it at Swipe Speed (smoothed, like the soup flick), the swipe counts, partway through the
//     sweep. Drifting the knife across the board, or the follow-through of a cut, doesn't do it; a real swing does.
//     The sweep starts over if the knife stops, turns back or leaves the zone.
//   - Not a chop: the motion must be mostly sideways rather than down, and the knife has to have been out
//     of the ingredient for Chop Guard seconds.
// One sweep = one swipe. The board's +X axis is "right" (toward the plating station).
//
// Feedback: a scraping rumble and sound while the edge drags on the board, a streak under the edge, and a
// whoosh and a sharp pulse on the swipe, and a tick as the pieces land.
public class BoardSwipeDetector : MonoBehaviour
{
    [SerializeField] Blade blade;
    [Tooltip("The cutting board (a box). Its +X axis is 'right'.")]
    [SerializeField] Transform board;
    [SerializeField] Conductor conductor;

    [Header("Sweep")]
    [Tooltip("A sweep either way counts (the pieces still go to their station). Off = only toward the station.")]
    [SerializeField] bool anyDirection = false;
    [Tooltip("The knife's lowest point must be at most this high above the board's top (meters).")]
    [SerializeField, Min(0.01f)] float sweepHeight = 0.08f;
    [Tooltip("How far past the board's edges still counts (meters).")]
    [SerializeField, Min(0f)] float sweepMargin = 0.08f;
    [Tooltip("Distance (meters) the knife must travel toward the station in one sweep.")]
    [SerializeField, Min(0.02f)] float sweepDistance = 0.15f;
    [Tooltip("Speed (m/s) the knife must reach toward the station at some point in the sweep: a swing, not a drift.")]
    [SerializeField, Min(0f)] float swipeSpeed = 0.7f;
    [Tooltip("At least this fraction of the sweep's movement must be sideways along the board (a chop is mostly downward).")]
    [SerializeField, Range(0f, 1f)] float sideways = 0.5f;
    [Tooltip("Moving back toward where it started by more than this (meters) starts the sweep over from there.")]
    [SerializeField, Min(0.005f)] float turnBack = 0.04f;
    [Tooltip("Holding the knife still (slower than Stall Speed, m/s) for Stall Time seconds starts the sweep over.")]
    [SerializeField, Min(0f)] float stallSpeed = 0.06f;
    [SerializeField, Min(0.05f)] float stallTime = 0.5f;
    [Tooltip("Leaving the zone for longer than this (seconds) ends the sweep.")]
    [SerializeField, Min(0f)] float exitGrace = 0.1f;
    [Tooltip("A sweep only starts this many seconds after the knife last chopped (the chop's follow-through isn't a swipe).")]
    [SerializeField, Min(0f)] float chopGuard = 0.15f;

    [Header("Contact (for the scrape feedback)")]
    [Tooltip("The edge is touching the board when its lowest point is at most this high above the board's top (meters)...")]
    [SerializeField, Min(0f)] float contactHeight = 0.04f;
    [Tooltip("...and no deeper than this below it.")]
    [SerializeField, Min(0f)] float maxDepth = 0.12f;
    [Tooltip("How far past the board's edges still counts as on it (meters).")]
    [SerializeField, Min(0f)] float boardMargin = 0.05f;
    [Tooltip("Drag speed is measured over this many seconds.")]
    [SerializeField, Min(0.01f)] float speedWindow = 0.05f;

    [Header("Haptics")]
    [SerializeField] bool haptics = true;
    [Tooltip("Scraping rumble while the edge drags on the board: Min when slow, Max at Full Scrape Speed.")]
    [SerializeField, Range(0f, 1f)] float scrapeMin = 0.03f;
    [SerializeField, Range(0f, 1f)] float scrapeMax = 0.3f;
    [SerializeField, Min(0.1f)] float fullScrapeSpeed = 1.2f;
    [SerializeField, Min(0f)] float minScrapeSpeed = 0.08f;
    [SerializeField, Min(0.02f)] float scrapeInterval = 0.05f;
    [Tooltip("Pulse when a swipe registers but there's no note for it (only without a Conductor).")]
    [SerializeField, Range(0f, 1f)] float swipeAmplitude = 0.4f;
    [SerializeField, Min(0f)] float swipeDuration = 0.05f;
    [Tooltip("Pulse when a swipe hits its note.")]
    [SerializeField, Range(0f, 1f)] float hitAmplitude = 0.9f;
    [SerializeField, Min(0f)] float hitDuration = 0.1f;
    [Tooltip("Tick as the flung pieces land.")]
    [SerializeField, Range(0f, 1f)] float landAmplitude = 0.2f;
    [SerializeField, Min(0f)] float landDuration = 0.03f;

    [Header("Sound")]
    [SerializeField] AudioClip scrapeLoop;
    [SerializeField, Range(0f, 1f)] float scrapeVolume = 0.45f;
    [SerializeField] AudioClip whooshClip;
    [SerializeField, Range(0f, 1f)] float whooshVolume = 0.7f;

    [Header("Streak")]
    [Tooltip("Vertex-colored trail material (e.g. Art/Swipe/SwipeTrail). Empty = no streak.")]
    [SerializeField] Material trailMaterial;
    [SerializeField, Min(0.001f)] float trailWidth = 0.035f;
    [SerializeField, Min(0.01f)] float trailTime = 0.3f;
    [SerializeField] Color scrapeColor = new(1f, 1f, 1f, 0.35f);
    [SerializeField] Color swipeColor = new(1f, 1f, 1f, 0.9f);
    [SerializeField] Color hitColor = new(1f, 0.8f, 0.25f, 1f);
    [SerializeField, Min(0.01f)] float flashTime = 0.35f;

    [SerializeField] bool showDebugLogs;

    struct Sample { public float time; public Vector3 pos; } // board space: x along, y up from the top, z across

    XRGrabInteractable grab;
    readonly List<Sample> samples = new(); // the edge while touching the board, for the scrape feedback

    // the current sweep (board space)
    bool sweeping;            // origin is valid
    bool swiped;              // this sweep already counted
    Vector3 origin;           // where the sweep started (or turned around)
    float best;               // furthest it has got toward the station
    float peakAlong;          // fastest it has moved toward the station (m/s, smoothed)
    float sweepDir;           // +1 right, -1 left (0 = either, without a Conductor)
    float lastInZone = -10f, lastMoving;
    Vector3 lastPos;
    Vector3 velocity;         // board space, smoothed (like the soup flick)
    float lastPosTime;
    bool hasLastPos;
    float bestLogged;         // diagnostics: furthest a sweep got that didn't count

    float nextScrapeTime, lastHitTime = -10f, lastLandPulse, flashStart = -10f;
    Color flashColor;
    AudioSource scrapeSource, oneShots;
    TrailRenderer streak;

    public bool OnBoard { get; private set; }
    public float SpeedAlong { get; private set; } // m/s along the board while touching it, + = right
    // how far the current sweep has got, 0..1 of Sweep Distance (0 when no swipe is due)
    public float SweepProgress => sweeping && !swiped ? Mathf.Clamp01(best / sweepDistance) : 0f;

    void Awake()
    {
        if (blade == null) blade = GetComponent<Blade>();
        grab = GetComponentInParent<XRGrabInteractable>();

        scrapeSource = FeedbackUtil.CreateSource(transform, "Board scrape", true);
        scrapeSource.clip = scrapeLoop;
        oneShots = FeedbackUtil.CreateSource(transform, "Swipe sounds", false);

        if (trailMaterial != null && board != null)
        {
            // not under the board itself: it's non-uniformly scaled
            streak = FeedbackUtil.CreateTrail(board.parent, "Board swipe streak", trailMaterial, trailWidth, trailTime);
            streak.alignment = LineAlignment.TransformZ; // lie flat on the board
            FeedbackUtil.SetTrailColor(streak, scrapeColor, scrapeColor.a);
        }
    }

    void OnEnable() => IngredientTarget.AnyLanded += OnLanded;

    void OnDisable()
    {
        IngredientTarget.AnyLanded -= OnLanded;
        EndSweep(null);
        samples.Clear();
        hasLastPos = false;
        if (scrapeSource != null) scrapeSource.Stop();
        if (streak != null) streak.emitting = false;
    }

    void LateUpdate()
    {
        bool held = grab != null && grab.isSelected;
        if (!held || blade == null || board == null || blade.EdgeBase == null || blade.EdgeTip == null)
        {
            EndSweep(null);
            samples.Clear();
            hasLastPos = false;
            velocity = Vector3.zero;
            OnBoard = false;
            SpeedAlong = 0f;
            UpdateFeedback(false, Vector3.zero, 0f);
            return;
        }

        float now = Time.time;
        Vector3 a = ToBoard(blade.EdgeBase.position), b = ToBoard(blade.EdgeTip.position);
        Vector3 mid = (a + b) * 0.5f;
        float lowest = Mathf.Min(a.y, b.y);

        UpdateContact(now, a, b, lowest);
        UpdateSweep(now, mid, lowest);

        lastPos = mid;
        lastPosTime = now;
        hasLastPos = true;
    }

    // ---- the sweep ----

    void UpdateSweep(float now, Vector3 mid, float lowest)
    {
        float frameSpeed = hasLastPos && now > lastPosTime
            ? new Vector2(mid.x - lastPos.x, mid.z - lastPos.z).magnitude / (now - lastPosTime) : 0f;
        velocity = hasLastPos && now > lastPosTime ? Vector3.Lerp(velocity, (mid - lastPos) / (now - lastPosTime), 0.6f) : Vector3.zero;

        // which way the pieces have to go right now (0 = either); nothing is due = nothing to detect
        float dir = 0f;
        if (conductor != null)
        {
            Note due = conductor.DueSwipe();
            if (due == null) { EndSweep(null); return; }
            if (!anyDirection) dir = due.direction == SwipeDirection.Left ? -1f : 1f;
        }
        if (sweeping && dir != 0f && dir != sweepDir) EndSweep(null); // a different swipe is due now

        Vector2 half = HalfSize + Vector2.one * sweepMargin;
        bool inZone = Mathf.Abs(mid.x) <= half.x && Mathf.Abs(mid.z) <= half.y
                   && lowest <= sweepHeight && lowest >= -maxDepth;
        if (!inZone)
        {
            if (now - lastInZone > exitGrace) EndSweep("left the board");
            return;
        }
        lastInZone = now;

        // the chop's follow-through doesn't count: the sweep starts once it's over
        if (blade != null && now - blade.LastChopTime < chopGuard)
        {
            StartSweep(mid, dir, now);
            return;
        }

        if (!sweeping) StartSweep(mid, dir, now);

        // held still: start over from here
        if (frameSpeed >= stallSpeed) lastMoving = now;
        else if (now - lastMoving > stallTime)
        {
            if (best > turnBack) EndSweep("stopped");
            StartSweep(mid, dir, now);
            return;
        }

        // either way goes: the first clear movement picks the direction
        if (sweepDir == 0f)
        {
            float moved = mid.x - origin.x;
            if (Mathf.Abs(moved) < turnBack) return;
            sweepDir = Mathf.Sign(moved);
        }

        float progress = (mid.x - origin.x) * sweepDir;
        if (progress > best) best = progress;
        peakAlong = Mathf.Max(peakAlong, velocity.x * sweepDir);
        if (progress < best - turnBack)
        {
            // turned back (or still winding up the other way): the sweep starts again from here
            if (best > turnBack) EndSweep("turned back");
            StartSweep(mid, dir, now);
            return;
        }

        if (swiped || progress < sweepDistance) return;

        Vector3 moved3 = mid - origin;
        if (progress < sideways * moved3.magnitude)
        {
            if (showDebugLogs && bestLogged < progress)
            {
                bestLogged = progress;
                Debug.Log($"[Swipe] {Stamp} {progress * 100f:F0}cm sideways, but only {progress / moved3.magnitude:P0} of the movement (needs {sideways:P0}): moving {(moved3.y < 0f ? "down" : "up")} {Mathf.Abs(moved3.y) * 100f:F0}cm, across {Mathf.Abs(moved3.z) * 100f:F0}cm", this);
            }
            return;
        }

        // a swing, not a push: somewhere in the sweep it got going toward the station (the hand may already be
        // slowing down by the time it has gone far enough)
        if (peakAlong < swipeSpeed)
        {
            if (showDebugLogs && bestLogged < progress)
            {
                bestLogged = progress;
                Debug.Log($"[Swipe] {Stamp} {progress * 100f:F0}cm sideways, but only up to {peakAlong:F2} m/s toward the station (needs {swipeSpeed:F2})", this);
            }
            return;
        }

        swiped = true;
        SwipeDirection went = sweepDir > 0f ? SwipeDirection.Right : SwipeDirection.Left;
        // the swipe that's due (one going this way if two are open); with Any Direction it goes its own way
        Note target = conductor != null ? conductor.DueSwipe(went) : null;
        Swipe(target != null && anyDirection ? target.direction : went, progress, lowest);
    }

    void StartSweep(Vector3 at, float dir, float now)
    {
        sweeping = true;
        swiped = false;
        origin = at;
        best = 0f;
        peakAlong = 0f;
        sweepDir = dir;
        lastMoving = now;
        bestLogged = 0f;
    }

    void EndSweep(string why)
    {
        if (why != null && showDebugLogs && sweeping && !swiped && best >= sweepDistance * 0.4f)
            Debug.Log($"[Swipe] {Stamp} sweep {(sweepDir < 0f ? "left" : "right")} {why} after {best * 100f:F0}cm (needs {sweepDistance * 100f:F0}cm)", this);
        sweeping = false;
        swiped = false;
        best = 0f;
    }

    string Stamp => conductor != null ? $"song {conductor.SongTime:F2}s," : "";

    void Swipe(SwipeDirection direction, float distance, float height)
    {
        bool hit = conductor != null && conductor.RegisterAction(ActionType.ChopSwipe, direction);
        if (hit) lastHitTime = Time.time;

        if (haptics) GrabHaptics.Send(grab, hit ? hitAmplitude : swipeAmplitude, hit ? hitDuration : swipeDuration);
        if (whooshClip != null)
        {
            oneShots.pitch = Random.Range(0.95f, 1.1f);
            oneShots.PlayOneShot(whooshClip, whooshVolume);
        }
        flashStart = Time.time;
        flashColor = hit ? hitColor : swipeColor;

        if (showDebugLogs)
            Debug.Log($"[Swipe] {Stamp} swipe {direction} (knife went {(sweepDir > 0f ? "right" : "left")}) after {distance * 100f:F0}cm, knife {height * 100f:F0}cm above the board ({(hit ? "hit" : "no note")})", this);
    }

    // ---- touching the board: scrape feedback ----

    void UpdateContact(float now, Vector3 a, Vector3 b, float lowest)
    {
        // a flat edge drags along its middle; a tilted one along its lower end
        Vector3 contact = Mathf.Abs(a.y - b.y) < 0.02f ? (a + b) * 0.5f : (a.y < b.y ? a : b);
        Vector2 half = HalfSize + Vector2.one * boardMargin;
        OnBoard = Mathf.Abs(contact.x) <= half.x && Mathf.Abs(contact.z) <= half.y
               && lowest <= contactHeight && lowest >= -maxDepth;

        if (OnBoard) samples.Add(new Sample { time = now, pos = contact });
        else samples.Clear();
        while (samples.Count > 2 && now - samples[1].time >= speedWindow) samples.RemoveAt(0);

        Vector3 velocity = Vector3.zero;
        if (samples.Count >= 2)
        {
            float dt = samples[^1].time - samples[0].time;
            if (dt > 0.005f) velocity = (samples[^1].pos - samples[0].pos) / dt;
        }
        SpeedAlong = velocity.x;
        UpdateFeedback(OnBoard, contact, new Vector2(velocity.x, velocity.z).magnitude);
    }

    void UpdateFeedback(bool onBoard, Vector3 contactPoint, float speed)
    {
        float now = Time.time;
        float speed01 = Mathf.Clamp01(speed / fullScrapeSpeed);
        bool scraping = onBoard && speed >= minScrapeSpeed;

        // rumble and scrape sound follow the drag speed
        if (scraping && haptics && now >= nextScrapeTime)
        {
            GrabHaptics.Send(grab, Mathf.Lerp(scrapeMin, scrapeMax, speed01), scrapeInterval * 1.5f);
            nextScrapeTime = now + scrapeInterval;
        }
        FeedbackUtil.FadeLoop(scrapeSource, scraping ? scrapeVolume * Mathf.Lerp(0.25f, 1f, speed01) : 0f, 8f);
        if (scraping) scrapeSource.pitch = Mathf.Lerp(0.8f, 1.3f, speed01);

        if (streak == null) return;

        // streak on the board under the edge while dragging; flashes bright on a swipe
        streak.emitting = scraping && speed > 0.2f;
        if (onBoard)
        {
            Vector3 surface = contactPoint;
            surface.y = 0.003f;
            streak.transform.SetPositionAndRotation(FromBoard(surface), Quaternion.LookRotation(board.up));
        }

        float flash = 1f - Mathf.Clamp01((now - flashStart) / flashTime);
        if (flash > 0f || streak.widthMultiplier != trailWidth)
        {
            Color c = Color.Lerp(scrapeColor, flashColor, flash);
            FeedbackUtil.SetTrailColor(streak, c, c.a);
            streak.widthMultiplier = trailWidth * (1f + 0.8f * flash);
        }
    }

    void OnLanded(IngredientTarget target, bool liquid)
    {
        if (liquid || !haptics || grab == null || !grab.isSelected) return;
        float now = Time.time;
        if (now - lastHitTime > 2f || now - lastLandPulse < 0.08f) return;
        lastLandPulse = now;
        GrabHaptics.Send(grab, landAmplitude, landDuration);
    }

    // board space: origin at the middle of the top face, axes along the board (unscaled meters)
    Vector2 HalfSize => new(board.lossyScale.x * 0.5f, board.lossyScale.z * 0.5f);
    Vector3 TopCenter => board.position + board.up * (board.lossyScale.y * 0.5f);

    Vector3 ToBoard(Vector3 world)
    {
        Vector3 d = world - TopCenter;
        return new Vector3(Vector3.Dot(d, board.right), Vector3.Dot(d, board.up), Vector3.Dot(d, board.forward));
    }

    Vector3 FromBoard(Vector3 p) => TopCenter + board.right * p.x + board.up * p.y + board.forward * p.z;
}
