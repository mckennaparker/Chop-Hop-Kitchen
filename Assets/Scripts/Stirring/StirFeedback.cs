using UnityEngine;

// Sound and soup motion for stirring. Lives on the pot.
//   Swish:  a looping liquid swish whenever the player stirs (with or without a note), louder and a little
//           higher the faster they stir.
//   Riser:  during a stir note, a sustained tone whose pitch climbs from the note's start to its end.
//   Result: a chime when a stir note is completed, a dull "bwomp" when one is missed or dropped.
//   Swirl:  the soup surface spins the same way and at the same speed as the spoon is circling right now
//           (no momentum: it stops when you stop). It shows more clearly the faster you stir, and its spiral
//           arms flip to trail behind the motion when the stirring direction changes.
// All clips are swappable in the inspector.
public class StirFeedback : MonoBehaviour
{
    [SerializeField] StirDetector stirDetector;
    [SerializeField] Conductor conductor;

    [Header("Swish (any stirring)")]
    [SerializeField] AudioClip swishLoop;
    [SerializeField, Range(0f, 1f)] float swishVolume = 0.55f;
    [SerializeField] Vector2 swishPitch = new(0.85f, 1.2f); // slow .. full-speed stirring
    [Tooltip("Seconds to fade the swish in/out.")]
    [SerializeField, Min(0.01f)] float swishFade = 0.12f;

    [Header("Riser (during a stir note)")]
    [SerializeField] AudioClip riserLoop;
    [SerializeField, Range(0f, 1f)] float riserVolume = 0.35f;
    [SerializeField] Vector2 riserPitch = new(0.8f, 1.6f);  // start .. end of the note
    [SerializeField, Min(0.01f)] float riserFade = 0.08f;

    [Header("Results")]
    [SerializeField] AudioClip completeClip;
    [SerializeField, Range(0f, 1f)] float completeVolume = 0.8f;
    [SerializeField] AudioClip failClip;
    [SerializeField, Range(0f, 1f)] float failVolume = 0.6f;

    [Header("Swirl")]
    [Tooltip("Pivot that spins with the stirring (unrotated, at the soup surface). Its child disc renderer's alpha follows the spin speed.")]
    [SerializeField] Transform swirl;
    [Tooltip("Soup spin per degree/second of spoon circling (1 = same speed as the spoon).")]
    [SerializeField, Min(0f)] float swirlFollow = 1f;
    [Tooltip("Spin speed (degrees/second) at which the swirl is fully visible.")]
    [SerializeField, Min(10f)] float swirlFullSpeed = 360f;
    [SerializeField, Range(0f, 1f)] float swirlIdleAlpha = 0f;
    [SerializeField, Range(0f, 1f)] float swirlMaxAlpha = 0.7f;
    [Tooltip("Flip if the spiral arms lead instead of trail the motion.")]
    [SerializeField] bool invertSpiral;
    [SerializeField] Color swirlColor = new(1f, 1f, 1f, 1f);

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");

    AudioSource swish, riser, oneShots;
    Renderer swirlRenderer;
    Vector3 discScale;
    MaterialPropertyBlock block;
    float swirlSpeed, swirlAlpha; // degrees per second, current alpha

    void Awake()
    {
        swish = CreateSource("Swish", swishLoop, true);
        riser = CreateSource("Riser", riserLoop, true);
        oneShots = CreateSource("Stir results", null, false);

        if (swirl != null) swirlRenderer = swirl.GetComponentInChildren<Renderer>(); // the pivot spins; the disc can be a child
        if (swirlRenderer != null) discScale = swirlRenderer.transform.localScale;
        block = new MaterialPropertyBlock();
        ApplySwirlAlpha(swirlIdleAlpha);
    }

    AudioSource CreateSource(string label, AudioClip clip, bool loop)
    {
        var go = new GameObject(label);
        go.transform.SetParent(transform, false);
        var source = go.AddComponent<AudioSource>();
        source.clip = clip;
        source.loop = loop;
        source.playOnAwake = false;
        source.volume = loop ? 0f : 1f; // loops fade in; one-shots use their own volume scale
        source.spatialBlend = 0.6f; // mostly 3D, so it comes from the pot without vanishing when you turn away
        source.minDistance = 0.5f;
        source.maxDistance = 6f;
        source.dopplerLevel = 0f;
        return source;
    }

    void OnEnable()
    {
        if (conductor == null) return;
        conductor.NoteHit += OnNoteHit;
        conductor.NoteMissed += OnNoteMissed;
    }

    void OnDisable()
    {
        if (conductor != null)
        {
            conductor.NoteHit -= OnNoteHit;
            conductor.NoteMissed -= OnNoteMissed;
        }
        if (swish != null) swish.Stop();
        if (riser != null) riser.Stop();
    }

    void Update()
    {
        float energy = stirDetector != null ? stirDetector.Energy : 0f;
        bool stirring = stirDetector != null && stirDetector.IsStirring;

        // swish: any stirring
        Fade(swish, stirring ? Mathf.Lerp(0.35f, 1f, energy) * swishVolume : 0f, swishVolume, swishFade);
        swish.pitch = Mathf.Lerp(swishPitch.x, swishPitch.y, energy);

        // riser: only while a stir note is being held
        Note held = stirDetector != null ? stirDetector.HeldNote : null;
        bool holding = held != null && held.holdState == HoldState.Holding && conductor != null;
        float progress = holding ? conductor.HoldProgress(held) : 0f;
        Fade(riser, holding ? riserVolume * Mathf.Lerp(0.6f, 1f, progress) : 0f, riserVolume, riserFade);
        if (holding) riser.pitch = Mathf.Lerp(riserPitch.x, riserPitch.y, progress);

        UpdateSwirl(energy, stirring);
    }

    // fades a looping source toward a volume (a full fade from 0 to `full` takes fadeTime), starting/stopping it as needed
    static void Fade(AudioSource source, float target, float full, float fadeTime)
    {
        if (source.clip == null) return;
        source.volume = Mathf.MoveTowards(source.volume, target, Time.deltaTime / fadeTime * Mathf.Max(full, 0.01f));
        if (source.volume > 0.001f && !source.isPlaying) source.Play();
        else if (source.volume <= 0.001f && target <= 0f && source.isPlaying) source.Stop();
    }

    void UpdateSwirl(float energy, bool stirring)
    {
        if (swirl == null) return;

        // directly the spoon's current circling speed (StirRate is 0 when not stirring)
        swirlSpeed = stirring ? stirDetector.StirRate * swirlFollow : 0f;

        // StirRate and Rotate both use + = clockwise seen from above, so the soup turns the same way as the spoon
        swirl.Rotate(Vector3.up, swirlSpeed * Time.deltaTime, Space.Self);

        // spiral arms trail the motion: mirror the disc for the other direction. It only flips while the spin
        // passes through slow, when the swirl is nearly invisible anyway.
        if (swirlRenderer != null && Mathf.Abs(swirlSpeed) > 20f)
        {
            bool clockwise = swirlSpeed > 0f;
            float sign = clockwise != invertSpiral ? -1f : 1f;
            Transform disc = swirlRenderer.transform;
            if (Mathf.Sign(disc.localScale.x) != sign)
                disc.localScale = new Vector3(Mathf.Abs(discScale.x) * sign, discScale.y, discScale.z);
        }

        // visibility follows the soup's actual spin speed, so faster stirring = a stronger swirl
        float speed01 = Mathf.Clamp01(Mathf.Abs(swirlSpeed) / swirlFullSpeed);
        float targetAlpha = Mathf.Lerp(swirlIdleAlpha, swirlMaxAlpha, Mathf.Sqrt(speed01));
        swirlAlpha = Mathf.MoveTowards(swirlAlpha, targetAlpha, Time.deltaTime * 6f); // only a quick fade, so it doesn't pop
        ApplySwirlAlpha(swirlAlpha);
    }

    void ApplySwirlAlpha(float alpha)
    {
        if (swirlRenderer == null) return;
        swirlRenderer.enabled = alpha > 0.005f;
        Color c = swirlColor;
        c.a *= alpha;
        swirlRenderer.GetPropertyBlock(block);
        block.SetColor(BaseColorId, c);
        block.SetColor(ColorId, c);
        swirlRenderer.SetPropertyBlock(block);
    }

    void OnNoteHit(Note note, double delta)
    {
        if (note.type == ActionType.Stir && completeClip != null)
            oneShots.PlayOneShot(completeClip, completeVolume);
    }

    void OnNoteMissed(Note note)
    {
        if (note.type == ActionType.Stir && failClip != null)
            oneShots.PlayOneShot(failClip, failVolume);
    }
}
