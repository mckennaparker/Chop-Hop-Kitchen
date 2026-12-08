using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Haptics;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

// Sends a haptic impulse to every controller currently holding an interactable.
public static class GrabHaptics
{
    public static void Send(IXRSelectInteractable interactable, float amplitude, float duration)
    {
        if (interactable == null || amplitude <= 0f || duration <= 0f) return;

        amplitude = Mathf.Clamp01(amplitude);
        var selecting = interactable.interactorsSelecting;
        for (int i = 0; i < selecting.Count; i++)
        {
            IXRSelectInteractor interactor = selecting[i];
            if (interactor is XRBaseInputInteractor input)
            {
                input.SendHapticImpulse(amplitude, duration);
            }
            else if (interactor is Component c)
            {
                var player = c.GetComponentInParent<HapticImpulsePlayer>();
                if (player != null) player.SendHapticImpulse(amplitude, duration);
            }
        }
    }
}
