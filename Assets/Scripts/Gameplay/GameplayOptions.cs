using System;
using TMPro;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

// A/B test switches for how the game plays, each toggled by a button in the options panel and remembered
// between sessions (PlayerPrefs). Every change is logged with [ABTest] so playtests can be matched to settings.
//
//   Grab mode     Hold:   hold the select button to keep holding a tool (knife / ladle); let go to drop it.
//                 Toggle: press once to pick it up, press again to put it down.
//   Approach rate Slow / Slower: how quickly steps travel down the ticket lanes toward the hit line. Only the
//                 scroll speed changes; the chart and its timing are untouched. Slower = more look-ahead time,
//                 but steps sit closer together.
public class GameplayOptions : MonoBehaviour
{
    public enum GrabMode { Hold, Toggle }
    public enum ApproachRate { Slow, Slower }

    [Header("Grab mode")]
    [Tooltip("The hand interactors whose select button grabs tools. Empty = every NearFarInteractor in the scene.")]
    [SerializeField] XRBaseInputInteractor[] interactors = Array.Empty<XRBaseInputInteractor>();
    [SerializeField] GrabMode defaultGrabMode = GrabMode.Hold;
    [SerializeField] TMP_Text grabLabel;

    [Header("Approach rate")]
    [SerializeField] ApproachRate defaultApproach = ApproachRate.Slow;
    [Tooltip("Scroll speed multiplier for each rate (ticket prefabs' speeds are the Slow speed).")]
    [SerializeField, Min(0.1f)] float slowMultiplier = 1f;
    [SerializeField, Min(0.1f)] float slowerMultiplier = 0.75f;
    [SerializeField] TMP_Text approachLabel;

    [SerializeField] bool remember = true;

    const string GrabKey = "ChopHop.GrabMode";
    const string ApproachKey = "ChopHop.ApproachRate";

    public GrabMode Grab { get; private set; }
    public ApproachRate Approach { get; private set; }

    // read by every ticket lane each frame; 1 when there's no options object in the scene
    public static float ApproachMultiplier { get; private set; } = 1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => ApproachMultiplier = 1f;

    void Awake()
    {
        if (interactors.Length == 0)
            interactors = FindObjectsByType<NearFarInteractor>(FindObjectsInactive.Include, FindObjectsSortMode.None);

        SetGrabMode((GrabMode)Load(GrabKey, (int)defaultGrabMode), log: false);
        SetApproachRate((ApproachRate)Load(ApproachKey, (int)defaultApproach), log: false);
        Debug.Log($"[ABTest] Start: grab {Grab}, approach {Approach}", this);
    }

    void OnDestroy() => ApproachMultiplier = 1f;

    // ---- buttons
    public void ToggleGrabMode() => SetGrabMode(Grab == GrabMode.Hold ? GrabMode.Toggle : GrabMode.Hold);
    public void ToggleApproachRate() => SetApproachRate(Approach == ApproachRate.Slow ? ApproachRate.Slower : ApproachRate.Slow);

    public void SetGrabMode(GrabMode mode) => SetGrabMode(mode, log: true);

    public void SetApproachRate(ApproachRate rate) => SetApproachRate(rate, log: true);

    void SetGrabMode(GrabMode mode, bool log)
    {
        Grab = mode;
        // XRI's Toggle trigger: the first press starts selecting (grabs), the next press ends it (drops)
        var trigger = mode == GrabMode.Toggle
            ? XRBaseInputInteractor.InputTriggerType.Toggle
            : XRBaseInputInteractor.InputTriggerType.StateChange;
        foreach (XRBaseInputInteractor i in interactors)
            if (i != null) i.selectActionTrigger = trigger;

        if (grabLabel) grabLabel.text = mode == GrabMode.Hold ? "Grab: Hold button" : "Grab: Press to toggle";
        Save(GrabKey, (int)mode);
        if (log) Debug.Log($"[ABTest] Grab mode {mode} at {DateTime.Now:HH:mm:ss}", this);
    }

    void SetApproachRate(ApproachRate rate, bool log)
    {
        Approach = rate;
        ApproachMultiplier = rate == ApproachRate.Slower ? slowerMultiplier : slowMultiplier;
        if (approachLabel) approachLabel.text = rate == ApproachRate.Slow ? "Approach rate: Slow" : "Approach rate: Slower";
        Save(ApproachKey, (int)rate);
        if (log) Debug.Log($"[ABTest] Approach rate {rate} (x{ApproachMultiplier:0.##}) at {DateTime.Now:HH:mm:ss}", this);
    }

    int Load(string key, int fallback) => remember ? PlayerPrefs.GetInt(key, fallback) : fallback;

    void Save(string key, int value)
    {
        if (!remember) return;
        PlayerPrefs.SetInt(key, value);
        PlayerPrefs.Save();
    }
}
