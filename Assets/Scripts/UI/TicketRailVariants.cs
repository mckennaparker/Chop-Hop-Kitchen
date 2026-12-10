using System;
using TMPro;
using UnityEngine;

// A/B test switch for the ticket rail: exactly one of the variant rails is shown at a time.
// Hook a settings button's OnClick to Toggle(). The choice is remembered between sessions (PlayerPrefs),
// and every switch is logged so playtest sessions can be matched to the variant they used.
public class TicketRailVariants : MonoBehaviour
{
    [Serializable]
    public class Variant
    {
        public string name = "A";
        [Tooltip("Shown on the settings button, e.g. \"Ticket UI: A (Big Lane)\".")]
        public string description = "";
        public GameObject root; // the rail canvas (with its own TicketRailView)
    }

    [SerializeField] Variant[] variants = Array.Empty<Variant>();
    [Tooltip("Optional: shows which variant is active, e.g. the label on the settings button.")]
    [SerializeField] TMP_Text label;
    [SerializeField] int defaultVariant;
    [SerializeField] bool remember = true;

    public const string PrefKey = "ChopHop.TicketRailVariant";

    public int Current { get; private set; } = -1;
    public event Action<int> Changed;

    void Awake()
    {
        int start = remember ? PlayerPrefs.GetInt(PrefKey, defaultVariant) : defaultVariant;
        Select(start);
    }

    public void Toggle() => Select((Current + 1) % Mathf.Max(1, variants.Length));

    public void Select(int index)
    {
        if (variants.Length == 0) return;
        index = Mathf.Clamp(index, 0, variants.Length - 1);

        // switch the old one off first so only one rail is ever subscribed to the conductor
        for (int i = 0; i < variants.Length; i++)
            if (i != index && variants[i].root) variants[i].root.SetActive(false);
        if (variants[index].root) variants[index].root.SetActive(true);

        bool changed = Current != index;
        Current = index;
        if (remember)
        {
            PlayerPrefs.SetInt(PrefKey, index);
            PlayerPrefs.Save();
        }

        Variant v = variants[index];
        if (label) label.text = string.IsNullOrEmpty(v.description) ? $"Ticket UI: {v.name}" : $"Ticket UI: {v.name} ({v.description})";
        if (changed)
        {
            Debug.Log($"[ABTest] Ticket rail variant {v.name} ({v.description}) at {DateTime.Now:HH:mm:ss}", this);
            Changed?.Invoke(index);
        }
    }
}
