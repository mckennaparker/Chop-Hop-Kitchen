using System.Collections.Generic;
using TMPro;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR;

// Fits the kitchen to the player's height. Once the headset is on and held steady, it measures the player's eye
// height and moves the XR rig up or down so the cutting board ends up at a comfortable working height for them
// (Table To Eye Ratio of their eye height: around elbow height, a little below). Moving the rig instead of the
// counters keeps everything in the kitchen lined up; the floor shifts by the same few centimeters.
//
// Runs once at start (Calibrate On Start) and again from the options panel's "Recalibrate height" button.
// Every calibration is logged with [Height] so playtests can be matched to it.
public class TableHeightCalibrator : MonoBehaviour
{
    [SerializeField] XROrigin origin;
    [Tooltip("The surface that should end up at a comfortable height (the cutting board, a box: its top is used).")]
    [SerializeField] Transform tableSurface;

    [Tooltip("Board top height as a fraction of the player's eye height. 0.6 puts it about 10 cm below the elbow (eye 1.60 m -> board 0.96 m).")]
    [SerializeField, Range(0.4f, 0.8f)] float tableToEyeRatio = 0.6f;
    [Tooltip("The rig moves at most this far (meters) either way, so a bad reading can't put the floor somewhere silly.")]
    [SerializeField, Min(0f)] float maxAdjust = 0.35f;
    [Tooltip("Readings with the eyes lower than this (meters) are ignored (headset on the desk, not on a head).")]
    [SerializeField, Min(0f)] float minEyeHeight = 0.9f;

    [Header("When")]
    [SerializeField] bool calibrateOnStart = true;
    [Tooltip("The head has to stay within Steady Range (meters) of the same height for this long (seconds) before it's measured.")]
    [SerializeField, Min(0f)] float steadyTime = 0.75f;
    [SerializeField, Min(0.001f)] float steadyRange = 0.03f;
    [Tooltip("Seconds to ease the rig to its new height (0 = jump).")]
    [SerializeField, Min(0f)] float moveTime = 0.4f;

    [Tooltip("Options-panel button label (optional).")]
    [SerializeField] TMP_Text label;

    float baseY;               // the rig's height as placed in the scene
    bool waiting;              // waiting for a steady head to measure
    float steadySince, steadyHeight;
    float fromY, toY, moveStart = -1f;

    public float EyeHeight { get; private set; }
    public float Offset => origin != null ? origin.transform.position.y - baseY : 0f;

    void Awake()
    {
        if (origin == null) origin = FindFirstObjectByType<XROrigin>();
        if (origin != null) baseY = origin.transform.position.y;
        SetLabel("Recalibrate height");
    }

    void Start()
    {
        if (calibrateOnStart) Recalibrate();
    }

    // options-panel button: measure again (stand naturally and look ahead)
    public void Recalibrate()
    {
        waiting = true;
        steadySince = -1f;
        SetLabel("Measuring height...");
    }

    void Update()
    {
        if (origin == null || tableSurface == null || origin.Camera == null) return;

        if (moveStart >= 0f)
        {
            float t = moveTime > 0f ? Mathf.Clamp01((Time.time - moveStart) / moveTime) : 1f;
            SetRigY(Mathf.Lerp(fromY, toY, Mathf.SmoothStep(0f, 1f, t)));
            if (t >= 1f) moveStart = -1f;
        }

        if (!waiting || !HeadTracked()) return;

        // eye height above the player's real floor (the rig's origin), whatever the rig's offset
        float eye = origin.Camera.transform.position.y - origin.transform.position.y;
        if (eye < minEyeHeight) { steadySince = -1f; return; }

        if (steadySince < 0f || Mathf.Abs(eye - steadyHeight) > steadyRange)
        {
            steadySince = Time.time;
            steadyHeight = eye;
            return;
        }
        if (Time.time - steadySince < steadyTime) return;

        waiting = false;
        Apply(eye);
    }

    void Apply(float eye)
    {
        EyeHeight = eye;
        float tableTop = tableSurface.position.y + tableSurface.lossyScale.y * 0.5f;
        float desired = eye * tableToEyeRatio;
        // raising the rig lowers the table relative to the player, and the other way round
        float offset = Mathf.Clamp(tableTop - baseY - desired, -maxAdjust, maxAdjust);

        fromY = origin.transform.position.y;
        toY = baseY + offset;
        moveStart = Time.time;

        SetLabel($"Recalibrate height ({eye * 100f:0} cm)");
        Debug.Log($"[Height] eye {eye:F2} m -> board wanted at {desired:F2} m above the floor (in the scene {tableTop - baseY:F2} m); rig moved {offset * 100f:+0;-0;0} cm", this);
    }

    void SetRigY(float y)
    {
        Vector3 p = origin.transform.position;
        p.y = y;
        origin.transform.position = p;
    }

    void SetLabel(string text)
    {
        if (label) label.text = text;
    }

    static readonly List<InputDevice> devices = new();

    // a real headset is on and tracking (in the editor without one, the camera just sits at its default height)
    static bool HeadTracked()
    {
        InputDevices.GetDevicesWithCharacteristics(InputDeviceCharacteristics.HeadMounted, devices);
        foreach (InputDevice d in devices)
        {
            if (!d.isValid) continue;
            if (d.TryGetFeatureValue(CommonUsages.userPresence, out bool present) && !present) continue;
            if (d.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) && tracked) return true;
        }
        return false;
    }
}
