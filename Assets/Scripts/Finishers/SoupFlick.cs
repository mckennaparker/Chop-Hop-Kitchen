using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

// The finish of a soup recipe: with the spoon down in the soup, flick it up and out of the pot on the beat and a
// serving of soup (with the order's pieces) is flung into the bowl the waiter holds out behind the stove.
// The flick is judged like any other step; WaiterService does the serving when it hits. A missed flick still
// gets the soup served, quietly, once the order is over. The H debug key does the same move.
//
// Put it on the pot (next to PotContents).
public class SoupFlick : MonoBehaviour
{
    [SerializeField] Conductor conductor;
    [SerializeField] PotVolume pot;
    [Tooltip("The bowl of the spoon.")]
    [SerializeField] Transform spoonTip;

    [Header("Flick")]
    [Tooltip("The spoon has to have been down in the pot this recently (seconds) for a flick to count.")]
    [SerializeField, Min(0f)] float insideGrace = 0.4f;
    [Tooltip("Speed of the spoon (m/s) that counts as a flick.")]
    [SerializeField, Min(0.1f)] float flickSpeed = 0.9f;
    [Tooltip("...of which at least this much has to be upward (m/s).")]
    [SerializeField, Min(0f)] float flickUpSpeed = 0.45f;
    [Tooltip("Seconds before another flick can count.")]
    [SerializeField, Min(0f)] float cooldown = 0.4f;

    [Header("Splash")]
    [Tooltip("Droplets thrown off the spoon by a flick (vertex-colored particle material, e.g. Art/UI/FeedbackSpark).")]
    [SerializeField] Material dropletMaterial;
    [SerializeField, Min(0)] int droplets = 14;
    [SerializeField] Color fallbackColor = new(0.85f, 0.45f, 0.2f);

    [Header("Feedback")]
    [SerializeField] AudioClip flickClip;
    [SerializeField, Range(0f, 1f)] float volume = 0.8f;
    [SerializeField, Range(0f, 1f)] float haptic = 0.6f;
    [SerializeField, Min(0f)] float hapticDuration = 0.1f;

    PotContents contents;
    IXRSelectInteractable spoonGrab;
    AudioSource source;
    ParticleSystem splash;
    Vector3 prevTip, velocity;
    bool hasPrev;
    float lastInside = -10f, lastFlick = -10f;

    void Awake()
    {
        contents = GetComponentInChildren<PotContents>();
        if (contents == null) contents = FindFirstObjectByType<PotContents>();
        if (spoonTip != null) spoonGrab = spoonTip.GetComponentInParent<XRGrabInteractable>();
        source = FeedbackUtil.CreateSource(transform, "Flick sounds", false);
        if (dropletMaterial != null) splash = BuildSplash();
    }

    void OnEnable()
    {
        if (conductor != null) conductor.NoteHit += OnNoteHit;
    }

    void OnDisable()
    {
        if (conductor != null) conductor.NoteHit -= OnNoteHit;
    }

    void Update()
    {
        if (spoonTip == null || pot == null) return;
        Vector3 p = spoonTip.position;
        float dt = Mathf.Max(Time.deltaTime, 1e-4f);
        if (hasPrev) velocity = Vector3.Lerp(velocity, (p - prevTip) / dt, 0.6f);
        prevTip = p;
        hasPrev = true;

        if (pot.Contains(p)) lastInside = Time.time;
        if (conductor == null || !conductor.IsPlaying) return;
        if (spoonGrab != null && !spoonGrab.isSelected) return;
        if (Time.time - lastInside > insideGrace || Time.time - lastFlick < cooldown) return;
        if (velocity.y < flickUpSpeed || velocity.magnitude < flickSpeed) return;

        // only while a flick is due, so lifting the spoon out any other time does nothing
        if (conductor.DueNote(ActionType.Flick) == null) return;
        lastFlick = Time.time;
        conductor.RegisterAction(ActionType.Flick);
    }

    void OnNoteHit(Note note, double delta)
    {
        if (note.type != ActionType.Flick) return;
        if (flickClip != null) source.PlayOneShot(flickClip, volume);
        if (spoonGrab != null && spoonGrab.isSelected) GrabHaptics.Send(spoonGrab, haptic, hapticDuration);
        Splash();
    }

    // a spray of soup droplets off the spoon (or the middle of the pot, for the debug key), along the flick
    void Splash()
    {
        if (splash == null) return;
        bool fromSpoon = spoonTip != null && Time.time - lastFlick < 0.2f;
        Vector3 at = fromSpoon ? spoonTip.position : (contents != null ? contents.Center : transform.position);
        Vector3 dir = fromSpoon && velocity.sqrMagnitude > 0.01f ? velocity.normalized : Vector3.up;
        Color color = contents != null && contents.SoupTint.a > 0.01f ? contents.SoupTint : fallbackColor;
        color.a = 1f;

        splash.transform.SetPositionAndRotation(at, Quaternion.LookRotation(dir));
        var main = splash.main;
        main.startColor = new ParticleSystem.MinMaxGradient(color, Color.Lerp(color, Color.white, 0.35f));
        splash.Emit(droplets);
    }

    ParticleSystem BuildSplash()
    {
        var go = new GameObject("Flick splash");
        go.transform.SetParent(transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.playOnAwake = false;
        main.loop = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.6f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.2f, 2.4f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.012f, 0.028f);
        main.gravityModifier = 1.2f;
        main.maxParticles = 128;
        var emission = ps.emission;
        emission.enabled = false;
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 22f;
        shape.radius = 0.02f;
        var size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.3f));
        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = dropletMaterial;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        return ps;
    }
}
