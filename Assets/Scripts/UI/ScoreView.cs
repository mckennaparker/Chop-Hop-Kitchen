using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Score, combo and multiplier readout. Put it on a panel at one end of the ticket rail.
// Also shows the fever meter: a bar that fills as hits come in quick succession and, during Fever Time, drains
// as the fever runs out (built under the panel at runtime if none is assigned).
public class ScoreView : MonoBehaviour
{
    [SerializeField] ScoreKeeper score;
    [SerializeField] TMP_Text scoreText;
    [SerializeField] TMP_Text comboText;
    [SerializeField] TMP_Text multiplierText;

    [Header("Feel")]
    [SerializeField] float countUpSharpness = 12f; // how fast the shown score catches up
    [SerializeField] float punchScale = 1.25f;     // combo/multiplier pop on change
    [SerializeField] float recoverSharpness = 10f;
    [SerializeField] Color comboColor = Color.white;
    [SerializeField] Color comboBrokenColor = new(0.9f, 0.3f, 0.3f);

    [Header("Fever meter")]
    [Tooltip("Filled image (horizontal). Empty = one is built under this panel.")]
    [SerializeField] Image feverFill;
    [SerializeField] TMP_Text feverLabel;
    [SerializeField] Color feverBuildingColor = new(1f, 0.55f, 0.1f);
    [SerializeField] Color feverColor = new(1f, 0.85f, 0.2f);
    [SerializeField] Color feverOffColor = new(1f, 1f, 1f, 0.15f);

    float shownScore;
    int shownScoreInt = -1;
    int lastCombo, lastMultiplier = 1;
    Image feverBack;
    bool shownFever;

    void Awake()
    {
        if (feverFill == null) BuildFeverBar();
    }

    // a labelled bar at the bottom of the panel's layout
    void BuildFeverBar()
    {
        var bar = new GameObject("FeverBar", typeof(RectTransform));
        bar.layer = gameObject.layer;
        bar.transform.SetParent(transform, false);
        var layout = bar.AddComponent<LayoutElement>();
        layout.preferredHeight = layout.minHeight = 34f;
        // the panel's layout sizes rows to what they ask for: ask for most of the panel's width
        float width = ((RectTransform)transform).rect.width;
        layout.preferredWidth = layout.minWidth = width > 1f ? width * 0.85f : 300f;
        feverBack = bar.AddComponent<Image>();
        feverBack.color = new Color(0f, 0f, 0f, 0.35f);
        feverBack.raycastTarget = false;

        var fill = new GameObject("Fill", typeof(RectTransform));
        fill.layer = gameObject.layer;
        fill.transform.SetParent(bar.transform, false);
        var fr = (RectTransform)fill.transform;
        fr.anchorMin = Vector2.zero;
        fr.anchorMax = Vector2.one;
        fr.offsetMin = new Vector2(3f, 3f);
        fr.offsetMax = new Vector2(-3f, -3f);
        feverFill = fill.AddComponent<Image>();
        feverFill.type = Image.Type.Filled;
        feverFill.fillMethod = Image.FillMethod.Horizontal;
        feverFill.fillOrigin = 0;
        feverFill.fillAmount = 0f;
        feverFill.raycastTarget = false;

        if (scoreText != null)
        {
            var label = new GameObject("FeverLabel", typeof(RectTransform));
            label.layer = gameObject.layer;
            label.transform.SetParent(bar.transform, false);
            var lr = (RectTransform)label.transform;
            lr.anchorMin = Vector2.zero;
            lr.anchorMax = Vector2.one;
            lr.offsetMin = lr.offsetMax = Vector2.zero;
            var text = label.AddComponent<TextMeshProUGUI>();
            text.font = scoreText.font;
            text.fontSize = 22f;
            text.fontStyle = FontStyles.Bold;
            text.alignment = TextAlignmentOptions.Center;
            text.color = Color.white;
            text.raycastTarget = false;
            text.text = "FEVER";
            feverLabel = text;
        }
    }

    void OnEnable()
    {
        if (score == null) return;
        score.Changed += Refresh;
        score.ComboBroken += OnComboBroken;
        Refresh();
    }

    void OnDisable()
    {
        if (score == null) return;
        score.Changed -= Refresh;
        score.ComboBroken -= OnComboBroken;
    }

    void Refresh()
    {
        if (score.Score == 0) shownScore = 0; // new song: don't count down from the last one

        comboText.text = score.Combo > 0 ? $"{score.Combo} combo" : "";
        multiplierText.text = score.InFever ? $"x{score.Multiplier} <size=70%>x{score.FeverMultiplier}</size>" : $"x{score.Multiplier}";

        if (score.Combo > lastCombo) Punch(comboText.transform);
        if (score.Multiplier > lastMultiplier) Punch(multiplierText.transform);
        lastCombo = score.Combo;
        lastMultiplier = score.Multiplier;
    }

    void OnComboBroken()
    {
        comboText.text = "Combo lost";
        comboText.color = comboBrokenColor;
        Punch(comboText.transform);
    }

    void Punch(Transform t) => t.localScale = Vector3.one * punchScale;

    void Update()
    {
        if (score == null) return;
        float dt = Time.unscaledDeltaTime;

        // roll the number up toward the real score
        shownScore = Mathf.Lerp(shownScore, score.Score, 1f - Mathf.Exp(-countUpSharpness * dt));
        if (Mathf.Abs(score.Score - shownScore) < 1f) shownScore = score.Score;
        int rounded = Mathf.RoundToInt(shownScore);
        if (rounded != shownScoreInt)
        {
            shownScoreInt = rounded;
            scoreText.text = rounded.ToString("N0");
        }

        float k = 1f - Mathf.Exp(-recoverSharpness * dt);
        comboText.transform.localScale = Vector3.Lerp(comboText.transform.localScale, Vector3.one, k);
        multiplierText.transform.localScale = Vector3.Lerp(multiplierText.transform.localScale, Vector3.one, k);
        comboText.color = Color.Lerp(comboText.color, comboColor, k * 0.3f);

        UpdateFever();
    }

    void UpdateFever()
    {
        if (feverFill == null) return;
        bool fever = score.InFever;
        feverFill.fillAmount = Mathf.Lerp(feverFill.fillAmount, score.FeverMeter, 1f - Mathf.Exp(-14f * Time.unscaledDeltaTime));

        Color c;
        if (fever)
        {
            // a throbbing gold during fever
            float throb = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 12f);
            c = Color.Lerp(feverColor, Color.white, throb * 0.35f);
        }
        else
        {
            // creeps from dim to hot orange as it fills; brightest just before it tips over
            c = Color.Lerp(feverOffColor, feverBuildingColor, Mathf.SmoothStep(0f, 1f, score.FeverMeter * 1.2f));
            if (score.FeverMeter > 0.8f) c = Color.Lerp(c, Color.white, (0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 18f)) * 0.3f);
        }
        feverFill.color = c;

        if (fever != shownFever)
        {
            shownFever = fever;
            if (feverLabel) feverLabel.text = fever ? "FEVER TIME! x2" : "FEVER";
            multiplierText.color = fever ? feverColor : Color.white;
            Punch(multiplierText.transform);
        }
        if (feverLabel)
            feverLabel.transform.localScale = Vector3.one * (fever ? 1f + 0.08f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 6f)) : 1f);
    }
}
