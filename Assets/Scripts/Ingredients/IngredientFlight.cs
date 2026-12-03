using System;
using System.Collections.Generic;
using UnityEngine;

// How flung ingredients fly. Each launcher (cutting station, pot) keeps its own copy in the inspector.
[Serializable]
public class FlightSettings
{
    [Tooltip("Seconds in the air: base + per meter travelled.")]
    [Min(0.05f)] public float baseDuration = 0.28f;
    [Min(0f)] public float durationPerMeter = 0.22f;
    [Tooltip("Height of the arc above the higher end: base + per meter travelled.")]
    [Min(0f)] public float arcHeight = 0.1f;
    [Min(0f)] public float arcPerMeter = 0.18f;
    [Tooltip("Seconds between pieces leaving, so a batch sprays out rather than moving as a block.")]
    [Min(0f)] public float stagger = 0.025f;
    [Tooltip("Tumble speed of solid pieces in flight (degrees per second).")]
    [Min(0f)] public float spinSpeed = 540f;
    [Tooltip("Paths that would pass closer than this to the player's head (horizontally) bow outward around them.")]
    [Min(0f)] public float playerClearance = 0.45f;

    [Header("Trail")]
    [Tooltip("Material for the streak behind each piece (vertex-colored, e.g. Art/Swipe/SwipeTrail). Empty = no trail.")]
    public Material trailMaterial;
    [Min(0f)] public float trailWidth = 0.035f;
    [Min(0.01f)] public float trailTime = 0.15f;
}

// Flies ingredients (cut pieces, soup) from where they are to an IngredientTarget along a quick arc,
// as if the player had flicked them there, then hands them to the target. Created on first use.
public class IngredientFlight : MonoBehaviour
{
    class Flight
    {
        public Transform piece;
        public IngredientTarget target;
        public bool liquid;
        public FlightSettings settings;
        public float startTime, duration, height;
        public bool started;
        public Vector3 from, to, bow, spinAxis;
        public Quaternion fromRotation;
        public TrailRenderer trail;
    }

    static IngredientFlight instance;
    readonly List<Flight> flights = new();

    public static int InFlight => instance != null ? instance.flights.Count : 0;

    // Sends `piece` to `target` after `delay` seconds. The piece must be kinematic (or have no physics);
    // the target owns it once it lands.
    public static void Launch(Transform piece, IngredientTarget target, bool liquid, float delay, Color trailColor, FlightSettings settings)
    {
        if (piece == null || target == null) return;
        if (instance == null)
        {
            instance = new GameObject("Ingredient Flights").AddComponent<IngredientFlight>();
        }
        instance.Add(piece, target, liquid, delay, trailColor, settings ?? new FlightSettings());
    }

    void Add(Transform piece, IngredientTarget target, bool liquid, float delay, Color trailColor, FlightSettings settings)
    {
        piece.SetParent(null, true);
        var f = new Flight
        {
            piece = piece,
            target = target,
            liquid = liquid,
            settings = settings,
            startTime = Time.time + Mathf.Max(0f, delay),
            spinAxis = UnityEngine.Random.onUnitSphere,
            trail = settings.trailMaterial != null ? GetTrail(piece, trailColor, settings) : null,
        };
        flights.Add(f);
    }

    static TrailRenderer GetTrail(Transform piece, Color color, FlightSettings s)
    {
        if (!piece.TryGetComponent(out TrailRenderer trail)) trail = piece.gameObject.AddComponent<TrailRenderer>();
        trail.sharedMaterial = s.trailMaterial;
        trail.time = s.trailTime;
        trail.minVertexDistance = 0.01f;
        trail.widthMultiplier = s.trailWidth;
        trail.widthCurve = AnimationCurve.Linear(0f, 1f, 1f, 0f);
        trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        trail.receiveShadows = false;
        Color faded = color; faded.a = 0f;
        trail.colorGradient = new Gradient
        {
            colorKeys = new[] { new GradientColorKey(color, 0f), new GradientColorKey(color, 1f) },
            alphaKeys = new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0f, 1f) },
        };
        trail.Clear();
        trail.emitting = false; // switched on when the piece actually takes off
        return trail;
    }

    void Update()
    {
        float now = Time.time;
        for (int i = flights.Count - 1; i >= 0; i--)
        {
            Flight f = flights[i];
            if (f.piece == null || f.target == null)
            {
                if (f.piece != null) Destroy(f.piece.gameObject);
                flights.RemoveAt(i);
                continue;
            }
            if (now < f.startTime) continue;
            if (!f.started) Begin(f);

            float t = Mathf.Clamp01((now - f.startTime) / f.duration);
            float arc = 4f * t * (1f - t);
            f.piece.position = Vector3.Lerp(f.from, f.to, t) + Vector3.up * (f.height * arc) + f.bow * arc;

            if (f.liquid)
            {
                // a blob of soup: no tumbling, just a slight stretch along its path
                float stretch = 1f + 0.5f * arc;
                Vector3 velocity = (f.to - f.from) + Vector3.up * (f.height * 4f * (1f - 2f * t)) + f.bow * 4f * (1f - 2f * t);
                if (velocity.sqrMagnitude > 1e-6f) f.piece.rotation = Quaternion.LookRotation(velocity);
                f.piece.localScale = new Vector3(f.piece.localScale.x, f.piece.localScale.x, f.piece.localScale.x * stretch);
            }
            else
            {
                f.piece.rotation = Quaternion.AngleAxis(f.settings.spinSpeed * (now - f.startTime), f.spinAxis) * f.fromRotation;
            }

            if (t >= 1f)
            {
                if (f.trail != null) f.trail.emitting = false;
                if (f.liquid) f.piece.localScale = Vector3.one * f.piece.localScale.x;
                flights.RemoveAt(i);
                f.target.Land(f.piece, f.liquid);
            }
        }
    }

    void Begin(Flight f)
    {
        f.started = true;
        f.from = f.piece.position;
        f.fromRotation = f.piece.rotation;
        f.to = f.target.ReserveLandingPoint(f.liquid);

        FlightSettings s = f.settings;
        float distance = Vector3.Distance(f.from, f.to);
        f.duration = s.baseDuration + s.durationPerMeter * distance;
        f.height = s.arcHeight + s.arcPerMeter * distance + Mathf.Max(0f, f.to.y - f.from.y);
        f.bow = BowAroundPlayer(f.from, f.to, s.playerClearance);

        if (f.trail != null)
        {
            f.trail.Clear();
            f.trail.emitting = true;
        }
    }

    // sideways offset (applied fully at mid-flight) that keeps the path out of the player's face
    static Vector3 BowAroundPlayer(Vector3 from, Vector3 to, float clearance)
    {
        Camera cam = Camera.main;
        if (cam == null || clearance <= 0f) return Vector3.zero;

        Vector2 head = new(cam.transform.position.x, cam.transform.position.z);
        Vector2 a = new(from.x, from.z), b = new(to.x, to.z);
        Vector2 ab = b - a;
        float s = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector2.Dot(head - a, ab) / ab.sqrMagnitude) : 0f;
        Vector2 closest = a + ab * s;
        Vector2 away = closest - head;
        float distance = away.magnitude;
        if (distance >= clearance) return Vector3.zero;

        if (distance < 1e-4f) away = new Vector2(-ab.y, ab.x); // straight through the head: go around either side
        away.Normalize();
        float atClosest = Mathf.Max(4f * s * (1f - s), 0.5f); // how much of the full bow applies at that point
        Vector2 bow = away * ((clearance - distance) / atClosest);
        return new Vector3(bow.x, 0f, bow.y);
    }
}
