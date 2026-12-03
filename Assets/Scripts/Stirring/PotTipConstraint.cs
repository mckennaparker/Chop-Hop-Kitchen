using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Transformers;

// Grab transformer that keeps a held tool's tip (the spoon bowl) inside the pot once it's dipped in.
//
// Instead of shoving the whole spoon away from the hand, it TILTS the spoon about the hand's grip so the
// tip slides along the wall, the way a real spoon leans when you push it against the side of a pot. The wall
// is soft (the push eases in over the last couple of centimeters) and the constraint fades in/out over a
// short time, so nothing snaps. Lifting the tip above the rim frees it.
//
// The controller bumps when the tip hits the wall (harder for faster hits) and buzzes while the hand keeps
// pushing into it. Just resting the spoon against the wall is quiet.
//
// Setup: on the tool's XRGrabInteractable object, AFTER an XRGeneralGrabTransformer (grab transformers run in
// component order: the general one follows the hand, this one then corrects the result). Use the Instantaneous
// movement type so physics never fights the constraint.
public class PotTipConstraint : XRBaseGrabTransformer
{
    [SerializeField] PotVolume pot;
    [Tooltip("The point that must stay in the pot (the bowl of the spoon).")]
    [SerializeField] Transform tip;

    [Header("Wall")]
    [Tooltip("Closest the tip can get to the walls and floor (meters).")]
    [SerializeField, Min(0f)] float wallMargin = 0.012f;
    [Tooltip("Width of the soft zone before the margin where the push eases in (meters).")]
    [SerializeField, Min(0.001f)] float wallSoftness = 0.02f;
    [Tooltip("Most the spoon will tilt in the hand to stay in the pot. Push further and the spoon lets the pot go.")]
    [SerializeField, Range(5f, 90f)] float maxTilt = 55f;
    [Tooltip("Seconds to fade the constraint in when the tip enters the pot and out when it leaves, so it never snaps.")]
    [SerializeField, Min(0.01f)] float fadeTime = 0.12f;

    [Header("Haptics")]
    [SerializeField] bool wallHaptics = true;
    [Tooltip("Bump when the tip hits the wall: soft for a slow touch, full for a hit at Impact Full Speed.")]
    [SerializeField, Range(0f, 1f)] float impactAmplitudeSoft = 0.05f;
    [SerializeField, Range(0f, 1f)] float impactAmplitude = 0.3f;
    [SerializeField, Min(0.05f)] float impactFullSpeed = 0.6f;
    [SerializeField, Min(0f)] float impactDuration = 0.04f;
    [Tooltip("Buzz while the hand is moving further into the wall: min when barely pushing, max at fullStrengthDepth past it.")]
    [SerializeField, Range(0f, 1f)] float minPushAmplitude = 0.04f;
    [SerializeField, Range(0f, 1f)] float maxPushAmplitude = 0.5f;
    [SerializeField, Min(0.005f)] float fullStrengthDepth = 0.1f;
    [Tooltip("The hand must be pushing deeper at this speed (m/s) for the buzz to play...")]
    [SerializeField, Min(0f)] float minPushSpeed = 0.05f;
    [Tooltip("...unless it's at least this far past the wall (m), which buzzes anyway as a 'you're way off' warning.")]
    [SerializeField, Min(0.01f)] float alwaysBuzzDepth = 0.08f;
    [SerializeField, Min(0.01f)] float pulseInterval = 0.05f;
    [Tooltip("Hand overshoot below this (meters) doesn't count as touching.")]
    [SerializeField, Min(0f)] float contactDeadzone = 0.01f;

    Vector3 tipLocal, gripLocal; // in the tool's local space
    bool engaged;
    float weight;                // 0..1 how much of the correction is applied (fades with fadeTime)
    float lastWeightTime;
    Quaternion lastTilt = Quaternion.identity; // faded out after leaving the pot, instead of dropped at once
    bool touching;
    float lastDepth, lastDepthTime;
    float nextPulseTime;

    public bool IsInPot => engaged;
    public float WallPushDepth { get; private set; } // how far the hand is past the wall (meters)

    public override void OnLink(XRGrabInteractable grabInteractable)
    {
        base.OnLink(grabInteractable);
        CachePoints(grabInteractable);
    }

    public override void OnGrab(XRGrabInteractable grabInteractable)
    {
        base.OnGrab(grabInteractable);
        CachePoints(grabInteractable); // the grip may have changed (forehand / backhand)

        // start engaged if the spoon is grabbed while already in the pot (so it doesn't pass out through the
        // wall), but fade the correction in: the spoon jumps to the hand on grab, and snapping it to full tilt
        // in that same frame jerks it around
        engaged = tip != null && pot != null && pot.Contains(tip.position);
        weight = 0f;
        lastTilt = Quaternion.identity;
        lastWeightTime = Time.time;
        touching = false;
        WallPushDepth = lastDepth = 0f;
        lastDepthTime = Time.time;
    }

    void CachePoints(XRGrabInteractable grab)
    {
        Transform root = grab.transform;
        if (tip != null) tipLocal = root.InverseTransformPoint(tip.position);
        Transform attach = grab.attachTransform != null ? grab.attachTransform : root;
        gripLocal = root.InverseTransformPoint(attach.position);
    }

    public override void Process(XRGrabInteractable grabInteractable, XRInteractionUpdateOrder.UpdatePhase updatePhase,
                                 ref Pose targetPose, ref Vector3 localScale)
    {
        if (pot == null || tip == null) return;

        Vector3 grip = PointAt(targetPose, localScale, gripLocal);
        Vector3 desiredTip = PointAt(targetPose, localScale, tipLocal);

        if (!engaged) engaged = pot.Contains(desiredTip);      // dipped in
        else if (pot.IsAboveRim(desiredTip)) engaged = false;   // lifted out

        // how far the hand is past the walls (for haptics), before any softening
        float depth = engaged ? Vector3.Distance(pot.ClampInside(desiredTip, wallMargin), desiredTip) : 0f;

        Quaternion tilt = Quaternion.identity;
        if (engaged)
        {
            Vector3 softTip = pot.SoftClampInside(desiredTip, wallMargin, wallSoftness);
            tilt = Quaternion.FromToRotation(desiredTip - grip, softTip - grip);

            tilt.ToAngleAxis(out float angle, out _);
            if (angle > 180f) angle = 360f - angle;
            if (angle > maxTilt)
            {
                engaged = false; // the hand has gone far past the wall: let go of the pot (fades out)
                depth = 0f;
                tilt = Quaternion.identity;
            }
        }

        if (engaged) lastTilt = tilt;
        else tilt = lastTilt;

        UpdateWeight(); // after deciding `engaged`, so leaving starts fading this frame
        if (weight > 0f)
        {
            tilt = Quaternion.Slerp(Quaternion.identity, tilt, weight);

            // tilt the spoon about the grip, so the handle stays in the hand
            targetPose.position = grip + tilt * (targetPose.position - grip);
            targetPose.rotation = tilt * targetPose.rotation;

            // the tilt keeps the spoon's length, so the tip can still be a little out; nudge the rest
            if (engaged)
            {
                Vector3 tipNow = PointAt(targetPose, localScale, tipLocal);
                Vector3 nudge = pot.SoftClampInside(tipNow, wallMargin, wallSoftness) - tipNow;
                targetPose.position += nudge * weight;
            }
        }

        if (updatePhase == XRInteractionUpdateOrder.UpdatePhase.Dynamic)
        {
            WallPushDepth = depth;
            UpdateHaptics(grabInteractable, depth);
        }
    }

    void UpdateWeight()
    {
        float dt = Time.time - lastWeightTime;
        lastWeightTime = Time.time;
        weight = Mathf.MoveTowards(weight, engaged ? 1f : 0f, dt / fadeTime);
    }

    static Vector3 PointAt(Pose pose, Vector3 scale, Vector3 local)
        => pose.position + pose.rotation * Vector3.Scale(local, scale);

    void UpdateHaptics(XRGrabInteractable grabInteractable, float depth)
    {
        float dt = Mathf.Max(Time.time - lastDepthTime, 1e-4f);
        float pushSpeed = (depth - lastDepth) / dt; // + = hand moving further into the wall
        lastDepth = depth;
        lastDepthTime = Time.time;

        bool touchingNow = depth > contactDeadzone;
        if (wallHaptics && touchingNow)
        {
            if (!touching)
            {
                float hit = Mathf.Clamp01(pushSpeed / impactFullSpeed);
                GrabHaptics.Send(grabInteractable, Mathf.Lerp(impactAmplitudeSoft, impactAmplitude, hit), impactDuration);
                nextPulseTime = Time.time + impactDuration;
            }
            else if (Time.time >= nextPulseTime && (pushSpeed > minPushSpeed || depth > alwaysBuzzDepth))
            {
                // resting against the wall stays quiet; only pressing harder (or being far past it) buzzes
                float t = Mathf.Clamp01((depth - contactDeadzone) / fullStrengthDepth);
                GrabHaptics.Send(grabInteractable, Mathf.Lerp(minPushAmplitude, maxPushAmplitude, t), pulseInterval * 1.5f);
                nextPulseTime = Time.time + pulseInterval;
            }
        }
        touching = touchingNow;
    }
}
