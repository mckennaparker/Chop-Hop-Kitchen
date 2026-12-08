using System;
using UnityEngine;

// Somewhere flung ingredients can land: the pot, the tray next to the plate, the soup bowl.
// IngredientFlight asks it where the next piece should come down, then hands the piece over on landing.
// Landing plays a sound and a splash ring; subclasses decide what happens to the piece.
public abstract class IngredientTarget : MonoBehaviour
{
    [Tooltip("Optional: contents are cleared when the song (re)starts.")]
    [SerializeField] protected Conductor conductor;

    [Header("Landing feedback")]
    [SerializeField] AudioClip landClip;
    [SerializeField, Range(0f, 1f)] float landVolume = 0.6f;
    [SerializeField] AudioClip liquidLandClip;
    [SerializeField, Range(0f, 1f)] float liquidLandVolume = 0.8f;
    [Tooltip("Transparent ring material for the splash (e.g. Art/Chop/SpawnMarker). Empty = no ring.")]
    [SerializeField] Material splashMaterial;
    [SerializeField] Color splashColor = new(1f, 1f, 1f, 0.8f);
    [SerializeField, Min(0.01f)] float splashSize = 0.09f;

    protected Material SplashMaterial => splashMaterial;
    protected AudioSource FeedbackSource => source;

    // any piece landing anywhere: (target, liquid). Tools use it for a little "it arrived" haptic.
    public static event Action<IngredientTarget, bool> AnyLanded;

    AudioSource source;
    float lastSoundTime = -1f;

    protected virtual void Awake()
    {
        source = FeedbackUtil.CreateSource(transform, "Landing sounds", false, 0.8f);
    }

    protected virtual void OnEnable()
    {
        if (conductor != null) conductor.SongStarted += ClearContents;
    }

    protected virtual void OnDisable()
    {
        if (conductor != null) conductor.SongStarted -= ClearContents;
    }

    // removes everything that has landed here
    public abstract void ClearContents();

    // world point where the next piece should come down (called as it takes off)
    public abstract Vector3 ReserveLandingPoint(bool liquid);

    // the piece arrived; the target owns it from now on
    public void Land(Transform piece, bool liquid)
    {
        Vector3 at = piece.position;
        OnLand(piece, liquid);

        // a batch lands within a fraction of a second: don't stack every sound
        AudioClip clip = liquid ? liquidLandClip : landClip;
        if (clip != null && (liquid || Time.time - lastSoundTime > 0.045f))
        {
            source.pitch = UnityEngine.Random.Range(0.9f, 1.12f);
            source.PlayOneShot(clip, liquid ? liquidLandVolume : landVolume);
            lastSoundTime = Time.time;
        }
        if (splashMaterial != null)
            RingPulse.Spawn(splashMaterial, SplashPoint(at), SplashNormal, splashColor, splashSize * (liquid ? 1.6f : 1f), 0.35f);

        AnyLanded?.Invoke(this, liquid);
    }

    protected abstract void OnLand(Transform piece, bool liquid);

    protected virtual Vector3 SplashPoint(Vector3 landedAt) => landedAt;
    protected virtual Vector3 SplashNormal => transform.up;
}
