using Unity.XR.CoreUtils;
using UnityEngine;

// "Reset position" in the options panel: puts the player back where the kitchen was laid out for them, standing
// at the rig's starting spot and facing the counter, wherever they've wandered or turned to in their room. Only
// the rig moves (sideways and around); its height (TableHeightCalibrator) is kept.
public class PlayerPositionReset : MonoBehaviour
{
    [SerializeField] XROrigin origin;
    [Tooltip("Where the player's head should end up (only X/Z are used) and which way they should face. Empty = the rig's own position and facing at the start.")]
    [SerializeField] Transform spot;
    [SerializeField] bool resetOnStart;

    Vector3 startPosition;
    Vector3 startForward;

    void Awake()
    {
        if (origin == null) origin = FindFirstObjectByType<XROrigin>();
        if (origin == null) return;
        startPosition = origin.transform.position;
        startForward = origin.transform.forward;
    }

    void Start()
    {
        if (resetOnStart) ResetPosition();
    }

    public void ResetPosition()
    {
        if (origin == null || origin.Camera == null) return;
        Vector3 target = spot != null ? spot.position : startPosition;
        Vector3 forward = spot != null ? spot.forward : startForward;

        // turn so the head faces the counter...
        Vector3 head = Vector3.ProjectOnPlane(origin.Camera.transform.forward, Vector3.up);
        forward = Vector3.ProjectOnPlane(forward, Vector3.up);
        if (head.sqrMagnitude > 1e-4f && forward.sqrMagnitude > 1e-4f)
            origin.RotateAroundCameraUsingOriginUp(Vector3.SignedAngle(head, forward, Vector3.up));

        // ...then slide so it's over the spot, at the height it's at now
        target.y = origin.Camera.transform.position.y;
        origin.MoveCameraToWorldLocation(target);

        Debug.Log($"[Position] reset to {target.x:F2}, {target.z:F2}", this);
    }
}
