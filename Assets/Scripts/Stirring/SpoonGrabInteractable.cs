using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

// Grab interactable for the stirring spoon with two grips, picked at the moment it's grabbed:
//   Forehand - the bowl comes out of the thumb side of the fist, angled down in front of the hand (like a pen).
//   Backhand - the bowl comes out of the pinky side of the fist, pointing down (like a dagger).
// Whichever grip leaves the bowl pointing more downward for the way the hand is held wins, so reaching in
// palm-down gives a forehand grip and reaching in with the knuckles up/forward gives a backhand one.
//
// Each grip is just an attach transform: its position is where the hand holds the handle, its forward/up
// axes are the hand's forward/up while holding it. Rotate them in the scene to tune the angles.
public class SpoonGrabInteractable : XRGrabInteractable
{
    [Header("Grips")]
    [SerializeField] Transform forehandGrip;
    [SerializeField] Transform backhandGrip;
    [Tooltip("The bowl end (the point that stirs). Used to judge which grip points it down.")]
    [SerializeField] Transform bowlTip;
    [Tooltip("Prefer the forehand grip unless the backhand one points the bowl down by at least this much more (0-2).")]
    [SerializeField, Range(0f, 1f)] float forehandBias = 0.1f;

    public bool IsBackhand { get; private set; }

    protected override void OnSelectEntering(SelectEnterEventArgs args)
    {
        ChooseGrip(args.interactorObject);
        base.OnSelectEntering(args); // the grab (and the grab transformers) use the attach transform chosen above
    }

    void ChooseGrip(UnityEngine.XR.Interaction.Toolkit.Interactors.IXRSelectInteractor interactor)
    {
        if (forehandGrip == null || backhandGrip == null || bowlTip == null)
        {
            if (forehandGrip != null) attachTransform = forehandGrip;
            return;
        }

        Transform hand = interactor.GetAttachTransform(this);
        float forehand = Downwardness(forehandGrip, hand.rotation) + forehandBias;
        float backhand = Downwardness(backhandGrip, hand.rotation);

        IsBackhand = backhand > forehand;
        attachTransform = IsBackhand ? backhandGrip : forehandGrip;
    }

    // how much the bowl would point down (-1..1) if this grip were lined up with the hand
    float Downwardness(Transform grip, Quaternion handRotation)
    {
        // the grab rotates the spoon so the grip's rotation equals the hand's
        Quaternion gripInSpoon = Quaternion.Inverse(transform.rotation) * grip.rotation;
        Quaternion spoonRotation = handRotation * Quaternion.Inverse(gripInSpoon);

        Vector3 gripToBowl = transform.InverseTransformPoint(bowlTip.position) - transform.InverseTransformPoint(grip.position);
        Vector3 bowlDirection = spoonRotation * gripToBowl.normalized;
        return -bowlDirection.y;
    }
}
