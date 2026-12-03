using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

// After the player lets go of a grabbable tool, glides it back to where it started (e.g. the spoon back into
// the pot), so a dropped or fumbled tool is never lost. Uses the pose it had when the scene started.
[RequireComponent(typeof(XRGrabInteractable))]
public class ReturnToRest : MonoBehaviour
{
    [Tooltip("Seconds after release before it starts moving back.")]
    [SerializeField, Min(0f)] float delay = 0.4f;
    [Tooltip("Seconds the glide back takes.")]
    [SerializeField, Min(0.01f)] float duration = 0.35f;

    XRGrabInteractable grab;
    Rigidbody body;
    Vector3 restPosition;
    Quaternion restRotation;
    Vector3 fromPosition;
    Quaternion fromRotation;
    float releasedAt = -1f;

    void Awake()
    {
        grab = GetComponent<XRGrabInteractable>();
        body = GetComponent<Rigidbody>();
        restPosition = transform.position;
        restRotation = transform.rotation;
    }

    void OnEnable()
    {
        grab.selectEntered.AddListener(OnGrabbed);
        grab.selectExited.AddListener(OnReleased);
    }

    void OnDisable()
    {
        grab.selectEntered.RemoveListener(OnGrabbed);
        grab.selectExited.RemoveListener(OnReleased);
    }

    void OnGrabbed(SelectEnterEventArgs args) => releasedAt = -1f;

    void OnReleased(SelectExitEventArgs args)
    {
        if (grab.isSelected) return; // still held by the other hand
        releasedAt = Time.time;
    }

    void Update()
    {
        if (releasedAt < 0f) return;

        float t = (Time.time - releasedAt - delay) / duration;
        if (t < 0f)
        {
            fromPosition = transform.position;
            fromRotation = transform.rotation;
            return;
        }

        t = Mathf.Clamp01(t);
        float eased = t * t * (3f - 2f * t);
        Vector3 position = Vector3.Lerp(fromPosition, restPosition, eased);
        Quaternion rotation = Quaternion.Slerp(fromRotation, restRotation, eased);

        if (body != null)
        {
            if (!body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
            body.position = position;
            body.rotation = rotation;
        }
        transform.SetPositionAndRotation(position, rotation);

        if (t >= 1f) releasedAt = -1f;
    }
}
