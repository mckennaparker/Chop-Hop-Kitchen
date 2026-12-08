using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

// Chop swipe: the player drags the knife's edge quickly along the cutting board, left or right.
//
// The edge counts as on the board when its lowest point is within a few centimeters of the board's top (or
// pushed through it: the knife doesn't collide). A stroke is measured from where the edge started moving
// (touching down, or after slowing / turning around), so it can start anywhere, from rest. It registers the
// moment the edge is moving fast and fairly straight and the stroke has covered enough distance: partway
// through, not at its end, so it lands on the beat the player is aiming for. A stroke that starts at the
// ingredients (at or behind the furthest one on the side it's swiped away from, or a little past it into the
// board) only needs a short distance. One stroke = one swipe; it re-arms once the knife slows down or leaves
// the board. The board's +X axis is "right" (toward the plating station).
//
// Feedback: a scraping rumble and sound that follow the drag speed, a streak on the board under the edge, a
// whoosh and a sharp pulse on the swipe (stronger when it hits a note), and a tick as the pieces land.
public class BoardSwipeDetector : MonoBehaviour
{
    [SerializeField] Blade blade;
    [Tooltip("The cutting board (a box). Its +X axis is 'right'.")]
    [SerializeField] Transform board;
    [SerializeField] Conductor conductor;

    [Header("Contact")]
    [Tooltip("The edge is on the board when its lowest point is at most this high above the board's top (meters)...")]
    [SerializeField, Min(0f)] float contactHeight = 0.04f;
    [Tooltip("...and no deeper than this below it.")]
    [SerializeField, Min(0f)] float maxDepth = 0.12f;
    [Tooltip("How far past the board's edges still counts as on it (meters).")]
    [SerializeField, Min(0f)] float boardMargin = 0.05f;

    [Header("Swipe")]
    [Tooltip("Straightness is judged on the stroke over this many recent seconds.")]
    [SerializeField, Min(0.05f)] float swipeWindow = 0.15f;
    [Tooltip("Distance along the board (meters) a stroke must cover, from where it started.")]
    [SerializeField, Min(0.01f)] float minSwipeDistance = 0.09f;
    [Tooltip("...or just this much if it started at the ingredients (see Start Leniency).")]
    [SerializeField, Min(0.01f)] float minSweepDistance = 0.05f;
    [Tooltip("A stroke 'starts at the ingredients' if it starts behind the furthest one on the side it's swiped away from, or up to this far (meters) past that one's middle, into the board.")]
    [SerializeField, Min(0f)] float startLeniency = 0.06f;
    [Tooltip("While the edge moves slower than this (m/s), the stroke's start follows it (a stroke starts when it gets going).")]
    [SerializeField, Min(0f)] float strokeStartSpeed = 0.15f;
    [Tooltip("Speed along the board (m/s) the edge must be moving at right now.")]
    [SerializeField, Min(0.05f)] float minSwipeSpeed = 0.6f;
    [Tooltip("How much of the motion must be along the board rather than across it (0-1).")]
    [SerializeField, Range(0f, 1f)] float straightness = 0.7f;
    [Tooltip("After a swipe, the next one can only start once the edge slows below this (m/s) or leaves the board.")]
    [SerializeField, Min(0f)] float rearmSpeed = 0.25f;
    [Tooltip("Current speed is measured over this many seconds.")]
    [SerializeField, Min(0.01f)] float speedWindow = 0.05f;

    [Header("Haptics")]
    [SerializeField] bool haptics = true;
    [Tooltip("Scraping rumble while the edge drags on the board: Min when slow, Max at Full Scrape Speed.")]
    [SerializeField, Range(0f, 1f)] float scrapeMin = 0.03f;
    [SerializeField, Range(0f, 1f)] float scrapeMax = 0.3f;
    [SerializeField, Min(0.1f)] float fullScrapeSpeed = 1.2f;
    [SerializeField, Min(0f)] float minScrapeSpeed = 0.08f;
    [SerializeField, Min(0.02f)] float scrapeInterval = 0.05f;
    [Tooltip("Pulse when a swipe registers but there's no note for it.")]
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
    readonly List<Sample> samples = new();
    bool armed = true;
    bool hasStroke;           // strokeOrigin is valid
    Vector3 strokeOrigin;     // board space: where the current stroke started
    float strokeSign;         // which way it's going (+1 right, -1 left, 0 not yet)
    float lastContactTime = -1f, nextScrapeTime, lastHitTime = -10f, lastLandPulse, flashStart = -10f;
    Color flashColor;
    AudioSource scrapeSource, oneShots;
    TrailRenderer streak;

    public bool OnBoard { get; private set; }
    public float SpeedAlong { get; private set; } // m/s along the board, + = right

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
        ResetStroke();
        if (scrapeSource != null) scrapeSource.Stop();
        if (streak != null) streak.emitting = false;
    }

    void LateUpdate()
    {
        bool held = grab != null && grab.isSelected;
        if (!held || blade == null || board == null || blade.EdgeBase == null || blade.EdgeTip == null)
        {
            ResetStroke();
            UpdateFeedback(false, Vector3.zero, 0f);
            return;
        }

        float now = Time.time;
        Vector3 a = ToBoard(blade.EdgeBase.position), b = ToBoard(blade.EdgeTip.position);
        Vector3 low = a.y < b.y ? a : b;
        // a flat edge drags along its middle; a tilted one along its lower end
        Vector3 contactPoint = Mathf.Abs(a.y - b.y) < 0.02f ? (a + b) * 0.5f : low;

        Vector2 half = HalfSize + Vector2.one * boardMargin;
        OnBoard = Mathf.Abs(contactPoint.x) <= half.x && Mathf.Abs(contactPoint.z) <= half.y
               && low.y <= contactHeight && low.y >= -maxDepth;

        if (OnBoard)
        {
            lastContactTime = now;
            samples.Add(new Sample { time = now, pos = contactPoint });
        }
        else if (now - lastContactTime > 0.06f)
        {
            ResetStroke(); // left the board: the stroke is over
        }

        if (!OnBoard && showDebugLogs && Mathf.Abs(contactPoint.x) <= half.x && Mathf.Abs(contactPoint.z) <= half.y
                 && low.y > contactHeight && low.y < contactHeight + 0.1f && now - lastHighLog > 0.4f)
        {
            // over the board but too high to count: worth knowing if a swipe was meant
            float speed = Time.deltaTime > 0f ? Mathf.Abs(contactPoint.x - lastHighX) / Time.deltaTime : 0f;
            if (speed >= minSwipeSpeed)
            {
                lastHighLog = now;
                Debug.Log($"[Swipe] {Stamp} fast sweep over the board but the edge is {low.y * 100f:F1}cm up (counts from {contactHeight * 100f:F0}cm down)", this);
            }
        }
        lastHighX = contactPoint.x;

        while (samples.Count > 0 && now - samples[0].time > swipeWindow) samples.RemoveAt(0);

        Vector3 velocity = CurrentVelocity(now);
        SpeedAlong = velocity.x;
        float planarSpeed = new Vector2(velocity.x, velocity.z).magnitude;

        if (OnBoard)
        {
            UpdateStroke(contactPoint);
            DetectSwipe(contactPoint);
        }
        if (!armed && Mathf.Abs(SpeedAlong) < rearmSpeed) armed = true;

        UpdateFeedback(OnBoard, contactPoint, planarSpeed);
    }

    // the stroke starts where the edge touches down, and moves with it while it's slow or turns around
    void UpdateStroke(Vector3 contact)
    {
        float sign = Mathf.Abs(SpeedAlong) < strokeStartSpeed ? 0f : Mathf.Sign(SpeedAlong);
        if (!hasStroke || sign == 0f || (strokeSign != 0f && sign != strokeSign))
        {
            if (hasStroke && strokeSign != 0f) ReportNearMiss(sign == 0f ? "slowed down" : "turned around");
            strokeOrigin = contact;
            hasStroke = true;
        }
        strokeSign = sign;
    }

    void DetectSwipe(Vector3 contact)
    {
        if (!armed || samples.Count < 2 || !hasStroke || strokeSign == 0f) return;

        float dir = strokeSign;
        float stroke = (contact.x - strokeOrigin.x) * dir; // distance covered this stroke, in its direction

        Vector3 travel = samples[^1].pos - samples[0].pos;  // recent motion, for straightness
        float along = travel.x;
        float planar = new Vector2(travel.x, travel.z).magnitude;

        bool fast = Mathf.Abs(SpeedAlong) >= minSwipeSpeed;
        bool straight = along * dir > 0f && Mathf.Abs(along) >= straightness * planar;
        bool far = stroke >= minSwipeDistance || (stroke >= minSweepDistance && StartedAtIngredients(dir));
        if (far && fast && straight)
        {
            Swipe(dir > 0f ? SwipeDirection.Right : SwipeDirection.Left);
            nearMiss = null;
        }
        else if (showDebugLogs && Mathf.Abs(SpeedAlong) >= minSwipeSpeed * 0.6f)
        {
            // remember the closest this stroke came; logged when the stroke ends without a swipe
            nearMiss = $"{(dir > 0f ? "right" : "left")} at {Mathf.Abs(SpeedAlong):F2} m/s (needs {minSwipeSpeed:F2}), " +
                       $"{stroke * 100f:F1}cm so far (needs {minSwipeDistance * 100f:F0}, or {minSweepDistance * 100f:F0} from behind the ingredients), " +
                       $"{(straight ? "straight" : "NOT straight")}";
        }
    }

    float lastHighX;
    string nearMiss;     // diagnostics: why the current fast stroke hasn't counted (null = nothing to report)
    float lastHighLog = -10f;

    void ReportNearMiss(string why)
    {
        if (nearMiss != null && showDebugLogs)
            Debug.Log($"[Swipe] {Stamp} no swipe ({why}): best was {nearMiss}", this);
        nearMiss = null;
    }

    string Stamp => conductor != null ? $"song {conductor.SongTime:F2}s, frame {Time.unscaledDeltaTime * 1000f:F0}ms," : "";

    readonly List<Vector3> scratchCenters = new();

    // did this stroke start at or behind the furthest ingredient on the side it's moving away from (+ leniency)?
    bool StartedAtIngredients(float dir)
    {
        bool any = false;
        float furthest = 0f; // the middle of the trailing ingredient, along the swipe direction (board x * dir)
        foreach (Cuttable c in Cuttable.All)
        {
            if (c == null || !c.gameObject.activeInHierarchy) continue;
            Vector3 p = ToBoard(c.transform.position);
            Vector2 half = HalfSize;
            if (Mathf.Abs(p.x) > half.x || Mathf.Abs(p.z) > half.y) continue; // not on this board
            float back = p.x * dir;
            if (!any || back < furthest) furthest = back;
            any = true;
        }
        scratchCenters.Clear();
        foreach (SliceableIngredient ing in SliceableIngredient.All) if (!ing.Taken) ing.GetPieceCenters(scratchCenters);
        foreach (Vector3 center in scratchCenters)
        {
            Vector3 p = ToBoard(center);
            Vector2 half = HalfSize;
            if (Mathf.Abs(p.x) > half.x || Mathf.Abs(p.z) > half.y) continue; // not on this board
            float back = p.x * dir;
            if (!any || back < furthest) furthest = back;
            any = true;
        }
        return any && strokeOrigin.x * dir <= furthest + startLeniency;
    }

    void Swipe(SwipeDirection direction)
    {
        armed = false;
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

        if (showDebugLogs) Debug.Log($"Chop swipe {direction} at {SpeedAlong:F2} m/s ({(hit ? "hit" : "no note")})", this);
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

    Vector3 CurrentVelocity(float now)
    {
        if (samples.Count < 2) return Vector3.zero;
        Sample last = samples[^1];
        for (int i = samples.Count - 2; i >= 0; i--)
        {
            float dt = last.time - samples[i].time;
            if (dt >= speedWindow || i == 0)
                return dt > 0.005f ? (last.pos - samples[i].pos) / dt : Vector3.zero;
        }
        return Vector3.zero;
    }

    void ResetStroke()
    {
        ReportNearMiss("left the board");
        samples.Clear();
        armed = true;
        hasStroke = false;
        strokeSign = 0f;
        OnBoard = false;
        SpeedAlong = 0f;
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
