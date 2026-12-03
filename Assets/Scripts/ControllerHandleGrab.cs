using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

// Grab interactable for a handheld tool whose handle should BE the controller: when grabbed, the tool's handle
// lines up with the controller's own handle (its grip), so holding the controller feels like holding the tool.
//
// The controllers are tracked by their pointer (aim) pose, which is tilted relative to the physical handle. So
// on each grab this reads the controller's grip pose (OpenXR: along the closed fist, centred in it) and places
// the attach point so that the Handle transform lands exactly on the grip.
//
// Handle: a child at the middle of where the fist holds the tool, +Z (forward) pointing along the handle toward
// the working end (blade / bowl), +Y (up) out of the thumb side (a knife's spine). Without grip data (e.g. the
// device simulator) the handle lines up with the pointer pose instead.
public class ControllerHandleGrab : XRGrabInteractable
{
    [Header("Handle")]
    [Tooltip("Where the fist holds the tool: +Z toward the working end, +Y out of the thumb side.")]
    [SerializeField] protected Transform handle;
    [Tooltip("Line the handle up with the controller's handle when grabbed.")]
    [SerializeField] protected bool alignToController = true;

    Transform handleAttach; // the attach point placed on each grab

    protected bool AlignsToController => alignToController && handle != null;

    protected override void OnSelectEntering(SelectEnterEventArgs args)
    {
        if (AlignsToController) PlaceAttach(args.interactorObject);
        base.OnSelectEntering(args); // the grab (and grab transformers) use the attach point set above
    }

    void PlaceAttach(IXRSelectInteractor interactor)
    {
        if (handleAttach == null)
        {
            handleAttach = new GameObject("Handle attach (runtime)").transform;
            handleAttach.SetParent(transform, false);
        }

        // the interactor's attach pose (A) and the controller's grip pose (G), both in world space; the tool is
        // held so that its handle sits on G while its attach point sits on A
        Transform a = interactor.GetAttachTransform(this);
        Pose grip;
        if (!TryGetGripPose(interactor, a, out grip)) grip = new Pose(a.position, a.rotation);

        Quaternion inv = Quaternion.Inverse(grip.rotation);
        Quaternion relRot = inv * a.rotation;                  // A in G's frame
        Vector3 relPos = inv * (a.position - grip.position);

        Vector3 worldPos = handle.position + handle.rotation * relPos;
        handleAttach.SetPositionAndRotation(worldPos, handle.rotation * relRot);
        handleAttach.localScale = Vector3.one;
        attachTransform = handleAttach;
    }

    // the controller's grip pose in world space, from the XR device (tracking space -> the controller's parent)
    static bool TryGetGripPose(IXRSelectInteractor interactor, Transform interactorAttach, out Pose pose)
    {
        pose = default;
        XRNode node;
        switch (interactor.handedness)
        {
            case InteractorHandedness.Left: node = XRNode.LeftHand; break;
            case InteractorHandedness.Right: node = XRNode.RightHand; break;
            default: return false;
        }

        InputDevice device = InputDevices.GetDeviceAtXRNode(node);
        if (!device.isValid
            || !device.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 position)
            || !device.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion rotation))
            return false;

        // the controller object is driven in tracking space under the rig's camera offset
        Transform controller = FindControllerRoot(interactor.transform);
        Transform space = controller != null ? controller.parent : null;
        if (space == null) return false;

        pose = new Pose(space.TransformPoint(position), space.rotation * rotation);
        return true;
    }

    // the object the TrackedPoseDriver moves (the interactor's controller)
    static Transform FindControllerRoot(Transform from)
    {
        for (Transform t = from; t != null; t = t.parent)
            if (t.GetComponent<UnityEngine.InputSystem.XR.TrackedPoseDriver>() != null) return t;
        return null;
    }

    void OnDrawGizmosSelected()
    {
        if (handle == null) return;
        Gizmos.color = Color.blue;
        Gizmos.DrawLine(handle.position, handle.position + handle.forward * 0.08f);
        Gizmos.color = Color.green;
        Gizmos.DrawLine(handle.position, handle.position + handle.up * 0.04f);
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(handle.position, 0.015f);
    }
}
