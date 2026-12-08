using TMPro;
using UnityEngine;
using UnityEngine.UI;

// One step (note) inside an active ticket's lane. TicketView moves it; this only handles its looks.
[RequireComponent(typeof(RectTransform))]
public class StepView : MonoBehaviour
{
    [SerializeField] Image badge;          // circle behind the icon, tinted with the action color
    [SerializeField] Image icon;
    [SerializeField] TMP_Text label;       // "Chop"
    [SerializeField] TMP_Text stationHint; // "Stove", only shown when this step needs a different station
    [SerializeField] GameObject hitMark;   // check stamp, off until hit
    [SerializeField] GameObject missMark;  // red X, off until missed
    [SerializeField] TMP_Text judgement;   // Perfect / Good / Miss
    [SerializeField] bool showTimingMs;    // adds "+12 ms" to hits; handy while calibrating
    [Tooltip("Swipes show just their arrow, in the action color, this much bigger than the badge (no circle).")]
    [SerializeField, Min(0.1f)] float swipeArrowScale = 2f;
    [Tooltip("On: swipes show just a big arrow (no badge). Off: swipes get a badge like every other step.")]
    [SerializeField] bool swipeArrowOnly = true;
    [Tooltip("Optional: the step's content, scaled up while it's the next thing to do (see Emphasize).")]
    [SerializeField] RectTransform emphasisRoot;

    public Note Note { get; private set; }
    public RectTransform Rect { get; private set; }

    public void Bind(Note note, ActionStyles.Entry style, bool showStation)
    {
        Note = note;
        Rect = (RectTransform)transform;

        // y is measured up from the lane's bottom edge, and the step is centred on its beat
        Rect.anchorMin = Rect.anchorMax = new Vector2(0.5f, 0f);
        Rect.pivot = new Vector2(0.5f, 0.5f);

        // swipes: a big solid arrow pointing the way to swipe, no badge; other steps: an icon on a colored badge
        bool arrow = swipeArrowOnly && note.IsSwipe && style.icon != null;
        if (badge)
        {
            badge.color = style.color;
            badge.enabled = !arrow;
        }
        if (icon)
        {
            icon.sprite = style.icon;
            icon.enabled = style.icon != null;
            icon.color = arrow ? style.color : Color.white;
            icon.preserveAspect = true;
            icon.rectTransform.localScale = ActionStyles.IconScale(note) * (arrow ? swipeArrowScale : 1f);
        }
        if (label) label.text = note.IsSwipe ? $"{style.label} {ActionStyles.Arrow(note.direction)}" : style.label;
        if (stationHint)
        {
            // swipes always say where the food goes; other steps name the station when it changes
            string hint = note.IsSwipe ? style.Hint(note.direction) : showStation ? style.station : "";
            stationHint.text = hint;
            stationHint.gameObject.SetActive(!string.IsNullOrEmpty(hint));
        }

        if (hitMark) hitMark.SetActive(false);
        if (missMark) missMark.SetActive(false);
        if (judgement) judgement.text = "";
    }

    // 0 = normal, 1 = fully emphasized (the next step, about to be due)
    public void Emphasize(float amount, float maxScale)
    {
        if (emphasisRoot == null) return;
        float s = Mathf.Lerp(1f, maxScale, Mathf.Clamp01(amount));
        emphasisRoot.localScale = new Vector3(s, s, 1f);
    }

    public void ShowResult(ActionStyles styles)
    {
        bool hit = Note.result is Judgement.Perfect or Judgement.Good;
        if (hitMark) hitMark.SetActive(hit);
        if (missMark) missMark.SetActive(!hit);

        if (judgement)
        {
            judgement.color = styles.JudgementColor(Note.result);
            judgement.text = hit && showTimingMs
                ? $"{Note.result} {Note.delta * 1000:+0;-0;0} ms"
                : Note.result.ToString();
        }
    }
}
