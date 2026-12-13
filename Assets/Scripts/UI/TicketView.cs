using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// One order ticket hanging on the rail.
//   Queued: compact. Name, a row of step icons, and a countdown.
//   Active: grows into a lane where steps travel toward the hit line in time with the song.
//   Done:   keeps the lane and shows a grade stamp; the rail then sends it to the pass.
// It always glides toward whichever slot it's parented to, so moving it is just MoveTo(slot).
//
// The lane can run top-to-bottom (Vertical: steps fall onto a hit line near the bottom) or right-to-left
// (Horizontal: steps slide left onto a hit line near the left edge). An optional "Now card" shows the next
// step big, with a ring that fills up as it comes due.
[RequireComponent(typeof(RectTransform))]
public class TicketView : MonoBehaviour
{
    public enum LaneAxis { Vertical, Horizontal }

    [Header("Header")]
    [SerializeField] TMP_Text title;    // "#1 Burger"
    [SerializeField] TMP_Text progress; // "2 / 5"
    [Tooltip("Optional: tinted with the first step's action color.")]
    [SerializeField] Image headerStrip;

    [Header("Compact body (queued)")]
    [SerializeField] GameObject compactBody;
    [SerializeField] RectTransform iconRow; // give it a HorizontalLayoutGroup
    [Tooltip("One per step. If it has a child Image named \"Glyph\", it's a badge with the glyph on top; otherwise the icon itself.")]
    [SerializeField] Image iconPrefab;
    [SerializeField] TMP_Text countdown;    // "In 6 beats"
    [Tooltip("Optional: a Filled image that empties as the ticket's start approaches.")]
    [SerializeField] Image countdownBar;

    [Header("Lane body (active)")]
    [SerializeField] GameObject laneBody;
    [SerializeField] RectTransform lane;              // the masked area (RectMask2D) steps scroll through
    [SerializeField] RectTransform beatLineContainer; // stretched over the lane by code
    [SerializeField] RectTransform stepContainer;     // stretched over the lane by code
    [SerializeField] RectTransform hitLine;           // placed at hitLineY by code
    [SerializeField] Image beatLinePrefab;
    [SerializeField] StepView stepPrefab;

    [Header("Now card (optional)")]
    [SerializeField] GameObject nowCard;
    [SerializeField] Image nowBadge;
    [SerializeField] Image nowGlyph;
    [SerializeField] TMP_Text nowLabel;   // "CHOP"
    [SerializeField] TMP_Text nowHint;    // "To plate" / "Turn to Stove" / "in 2"
    [SerializeField] Image nowRing;       // Filled radial: fills up as the step comes due
    [SerializeField] TMP_Text nowCaption; // "NOW" / "NEXT" / "KEEP STIRRING"
    [Tooltip("Beats before a step is due that the Now card's ring starts filling.")]
    [SerializeField, Min(0.25f)] float nowLeadBeats = 2f;

    [Header("Done")]
    [SerializeField] GameObject stamp;
    [SerializeField] TMP_Text stampText;

    [Header("Lane layout (canvas units)")]
    [SerializeField] LaneAxis axis = LaneAxis.Vertical;
    [SerializeField] float hitLineY = 60f;        // hit line distance from the lane's bottom (vertical) or left (horizontal) edge
    [Tooltip("Scroll speed at the Slow approach rate; the Slower option (GameplayOptions) scales it down. The chart itself never changes.")]
    [SerializeField] float unitsPerSecond = 160f;
    [SerializeField] int beatsPerMeasure = 4;
    [SerializeField] float beatLineThickness = 1f;
    [SerializeField] float measureLineThickness = 3f;
    [SerializeField] Color beatLineColor = new(0f, 0f, 0f, 0.12f);
    [SerializeField] Color measureLineColor = new(0f, 0f, 0f, 0.35f);
    [Tooltip("A step swells to this scale right on its hit time (1 = off). Needs the step's Emphasis Root.")]
    [SerializeField, Min(1f)] float nextStepScale = 1f;
    [Tooltip("How many beats either side of its hit time a step swells at the Slow approach rate (it peaks exactly on the beat). Slower approach rates stretch this to match their scroll speed.")]
    [SerializeField, Min(0.05f)] float emphasisBeats = 0.5f;

    [Header("Hold notes (stir)")]
    [SerializeField] float holdTailWidth = 34f;
    [SerializeField, Range(0f, 1f)] float holdTailAlpha = 0.45f;     // waiting
    [SerializeField, Range(0f, 1f)] float holdingTailAlpha = 0.95f;  // being held
    [SerializeField] Color missedTailColor = new(0.5f, 0.5f, 0.5f, 0.45f);

    [Header("Size and motion")]
    [SerializeField] Vector2 compactSize = new(220f, 150f);
    [SerializeField] Vector2 activeSize = new(260f, 520f);
    [SerializeField] float followSharpness = 10f; // higher = snappier moves between slots
    [SerializeField] float stampPunchScale = 1.6f;

    public Ticket Ticket { get; private set; }

    Conductor conductor;
    ActionStyles styles;
    RectTransform rect;
    readonly List<StepView> steps = new();
    readonly List<Image> beatLines = new();
    readonly List<(Note note, Image tail, Color color)> holdTails = new();
    Vector2 targetSize;
    int shownCountdown = int.MinValue;
    Note shownNowNote;
    bool shownNowHolding;

    bool Horizontal => axis == LaneAxis.Horizontal;

    public void Bind(Ticket ticket, Conductor conductor, ActionStyles styles)
    {
        Ticket = ticket;
        this.conductor = conductor;
        this.styles = styles;

        // hang from the slot: anchored at a point so sizeDelta is the size, pivot at the top so it grows downward
        rect = (RectTransform)transform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 1f);

        Stretch(beatLineContainer);
        Stretch(stepContainer);
        if (Horizontal)
        {
            hitLine.anchorMin = new Vector2(0f, 0f);
            hitLine.anchorMax = new Vector2(0f, 1f);
        }
        else
        {
            hitLine.anchorMin = new Vector2(0f, 0f);
            hitLine.anchorMax = new Vector2(1f, 0f);
        }
        hitLine.pivot = new Vector2(0.5f, 0.5f);
        hitLine.anchoredPosition = Along(hitLineY);

        title.text = $"#{ticket.id} {ticket.recipe.name}";
        if (headerStrip && ticket.notes.Count > 0) headerStrip.color = styles.Get(ticket.notes[0].type).color;

        string previousStation = null;
        foreach (Note note in ticket.notes)
        {
            ActionStyles.Entry style = styles.Get(note.type);

            Image icon = Instantiate(iconPrefab, iconRow);
            Transform glyph = icon.transform.Find("Glyph");
            ActionStyles.ApplyIcon(icon, glyph ? glyph.GetComponent<Image>() : null, style, note);

            if (note.IsHold) holdTails.Add((note, CreateHoldTail(), style.color));

            // tell the player where to turn on the first step and whenever the station changes
            StepView step = Instantiate(stepPrefab, stepContainer);
            step.Bind(note, style, showStation: style.station != previousStation);
            if (Horizontal)
            {
                // x is measured from the lane's left edge, centred vertically
                step.Rect.anchorMin = step.Rect.anchorMax = new Vector2(0f, 0.5f);
                step.Rect.pivot = new Vector2(0.5f, 0.5f);
            }
            steps.Add(step);
            previousStation = style.station;
        }

        if (nowCard) nowCard.SetActive(false);
        stamp.SetActive(false);
        SetState(TicketState.Queued);
        rect.sizeDelta = targetSize; // appear at full compact size rather than growing from zero
        FitIconRow();
        RefreshProgress();
    }

    // shrink the step icons if there are too many to fit the row at their prefab size
    void FitIconRow()
    {
        int n = iconRow.childCount;
        if (n == 0) return;
        var layout = iconRow.GetComponent<HorizontalLayoutGroup>();
        if (layout == null || layout.childControlWidth) return;
        float spacing = layout.spacing;
        float available = iconRow.rect.width - layout.padding.horizontal;
        float size = ((RectTransform)iconPrefab.transform).sizeDelta.x;
        float fit = Mathf.Min(size, (available - spacing * (n - 1)) / n);
        if (fit >= size) return;
        foreach (RectTransform child in iconRow)
            child.sizeDelta = new Vector2(fit, fit);
    }

    public void SetState(TicketState state)
    {
        bool expanded = state is TicketState.Active or TicketState.Done;
        compactBody.SetActive(!expanded);
        laneBody.SetActive(expanded);
        if (nowCard) nowCard.SetActive(state == TicketState.Active);
        targetSize = expanded ? activeSize : compactSize;

        if (state == TicketState.Done)
        {
            stamp.SetActive(true);
            stamp.transform.localScale = Vector3.one * stampPunchScale;
            stampText.text = Grade(Ticket);
        }
    }

    // reparent and let Update glide it into place
    public void MoveTo(RectTransform slot) => transform.SetParent(slot, worldPositionStays: true);

    public void OnNoteJudged(Note note)
    {
        int i = Ticket.notes.IndexOf(note);
        if (i >= 0) steps[i].ShowResult(styles);
        RefreshProgress();
    }

    public static string Grade(Ticket t)
    {
        if (t.misses == 0)
            return t.notes.TrueForAll(n => n.result == Judgement.Perfect) ? "Perfect" : "Served";
        return t.hits * 2 >= t.notes.Count ? "Sloppy" : "Burnt";
    }

    void Update()
    {
        if (Ticket == null) return;

        FollowSlot();
        if (compactBody.activeSelf) UpdateCountdown();
        if (laneBody.activeSelf) UpdateLane();
        if (nowCard && nowCard.activeSelf) UpdateNowCard();
    }

    void FollowSlot()
    {
        float k = 1f - Mathf.Exp(-followSharpness * Time.unscaledDeltaTime); // frame-rate independent lerp
        transform.localPosition = Vector3.Lerp(transform.localPosition, Vector3.zero, k);
        transform.localRotation = Quaternion.Slerp(transform.localRotation, Quaternion.identity, k);
        transform.localScale = Vector3.Lerp(transform.localScale, Vector3.one, k);
        rect.sizeDelta = Vector2.Lerp(rect.sizeDelta, targetSize, k);

        if (stamp.activeSelf)
            stamp.transform.localScale = Vector3.Lerp(stamp.transform.localScale, Vector3.one, k);
    }

    void UpdateCountdown()
    {
        double beatsLeft = (Ticket.startTime - conductor.SongTime) / conductor.Song.SecondsPerBeat;
        if (countdownBar) countdownBar.fillAmount = Mathf.Clamp01((float)(beatsLeft / QueueLeadBeats));

        int beats = Mathf.Max(0, (int)Math.Ceiling(beatsLeft));
        if (beats == shownCountdown) return; // only touch the text when the number changes
        shownCountdown = beats;
        countdown.text = beats == 1 ? "In 1 beat" : $"In {beats} beats";
    }

    // how many beats ahead the countdown bar starts full; matches the Conductor's default queue lead
    const float QueueLeadBeats = 8f;

    void UpdateLane()
    {
        double now = conductor.VisualTime;
        double spb = conductor.Song.SecondsPerBeat;
        float speed = Speed;

        foreach (StepView step in steps)
        {
            Note note = step.Note;
            step.Rect.anchoredPosition = Along(LanePos(note.time, now, speed));
            if (nextStepScale > 1f)
            {
                // swell only in the moment around the hit time, peaking exactly on it (so the pop IS the cue).
                // Holds stay full size from their start to their end. This depends on the song clock alone, never
                // on whether the step was performed, so the icon doesn't snap back the instant the action is done.
                double off = now < note.time ? note.time - now
                           : now > note.endTime ? now - note.endTime
                           : 0.0;
                // the window is tuned at the Slow rate and widens as the approach slows, so an icon always starts
                // growing the same distance from the hit line and the swell keeps pace with the scroll
                float window = emphasisBeats / GameplayOptions.ApproachMultiplier;
                float beatsOff = (float)(off / spb);
                float amount = Mathf.SmoothStep(0f, 1f, 1f - Mathf.Clamp01(beatsOff / window));
                step.Emphasize(amount, nextStepScale);
            }
        }

        foreach (var (note, tail, color) in holdTails)
        {
            // a bar from the note's start to its end, so the player sees how long to keep stirring
            RectTransform r = tail.rectTransform;
            float length = (float)(note.Duration * speed);
            r.anchoredPosition = Along(LanePos(note.time, now, speed));
            r.sizeDelta = Horizontal ? new Vector2(length, holdTailWidth) : new Vector2(holdTailWidth, length);
            tail.color = note.result == Judgement.Miss ? missedTailColor
                       : new Color(color.r, color.g, color.b,
                                   note.holdState == HoldState.Holding || note.judged ? holdingTailAlpha : holdTailAlpha);
        }

        UpdateBeatLines(now);
    }

    // the next step that still needs doing (a hold being performed counts until it's judged)
    Note NextNote()
    {
        foreach (Note n in Ticket.notes)
            if (!n.judged) return n;
        return null;
    }

    void UpdateNowCard()
    {
        Note next = NextNote();
        if (next == null)
        {
            if (nowCaption) nowCaption.text = "DONE";
            if (nowRing) nowRing.fillAmount = 1f;
            return;
        }

        ActionStyles.Entry style = styles.Get(next.type);
        bool holding = next.holdState == HoldState.Holding;
        double spb = conductor.Song.SecondsPerBeat;
        double beatsLeft = (next.time - conductor.VisualTime) / spb;

        if (next != shownNowNote || holding != shownNowHolding)
        {
            shownNowNote = next;
            shownNowHolding = holding;
            ActionStyles.ApplyIcon(nowBadge, nowGlyph, style, next);
            if (nowLabel)
                nowLabel.text = next.IsSwipe
                    ? $"{style.label.ToUpperInvariant()} {ActionStyles.Arrow(next.direction)}"
                    : style.label.ToUpperInvariant();
            if (nowRing) nowRing.color = style.color;
            if (nowHint)
            {
                // where the food goes for swipes; otherwise which station to face
                string hint = next.IsSwipe ? style.Hint(next.direction) : style.station;
                nowHint.text = hint;
                nowHint.gameObject.SetActive(!string.IsNullOrEmpty(hint));
            }
            if (nowBadge) nowBadge.transform.localScale = Vector3.one * 1.25f; // pop when it changes
        }

        if (nowRing)
            nowRing.fillAmount = holding
                ? 1f - conductor.HoldProgress(next)
                : 1f - Mathf.Clamp01((float)(beatsLeft / nowLeadBeats));

        if (nowCaption)
        {
            int beats = Mathf.CeilToInt((float)beatsLeft);
            nowCaption.text = holding ? "KEEP GOING!"
                            : beats <= 0 ? "NOW!"
                            : beats > nowLeadBeats ? "NEXT"
                            : beats.ToString();
        }

        // pulse the badge on every beat, and settle any pop
        if (nowBadge)
        {
            float k = 1f - Mathf.Exp(-12f * Time.unscaledDeltaTime);
            nowBadge.transform.localScale = Vector3.Lerp(nowBadge.transform.localScale, Vector3.one, k);
            double beatPhase = conductor.VisualTime / spb;
            float frac = (float)(beatPhase - Math.Floor(beatPhase));
            if (frac < 0.08f && beatsLeft <= nowLeadBeats && beatsLeft > -0.5)
                nowBadge.transform.localScale = Vector3.one * 1.08f;
        }
    }

    // scroll speed right now: the prefab's speed times the approach-rate option
    float Speed => unitsPerSecond * GameplayOptions.ApproachMultiplier;

    float LanePos(double time, double now, float speed) => hitLineY + (float)((time - now) * speed);

    Vector2 Along(float distance) => Horizontal ? new Vector2(distance, 0f) : new Vector2(0f, distance);

    float LaneLength => Horizontal ? lane.rect.width : lane.rect.height;

    // one line per beat across the visible part of the lane, thicker on the first beat of each measure
    void UpdateBeatLines(double now)
    {
        double spb = conductor.Song.SecondsPerBeat;
        float speed = Speed;
        double bottomTime = now - hitLineY / speed;
        double topTime = now + (LaneLength - hitLineY) / speed;
        int first = (int)Math.Floor(bottomTime / spb);
        int count = (int)Math.Ceiling(topTime / spb) - first + 1;

        while (beatLines.Count < count) beatLines.Add(CreateBeatLine());

        for (int i = 0; i < beatLines.Count; i++)
        {
            Image line = beatLines[i];
            bool used = i < count;
            if (line.gameObject.activeSelf != used) line.gameObject.SetActive(used);
            if (!used) continue;

            int beat = first + i;
            bool downbeat = ((beat % beatsPerMeasure) + beatsPerMeasure) % beatsPerMeasure == 0; // safe for negative beats
            float thickness = downbeat ? measureLineThickness : beatLineThickness;
            RectTransform r = line.rectTransform;
            r.anchoredPosition = Along(LanePos(beat * spb, now, speed));
            r.sizeDelta = Horizontal ? new Vector2(thickness, 0f) : new Vector2(0f, thickness);
            line.color = downbeat ? measureLineColor : beatLineColor;
        }
    }

    // drawn behind every step (first sibling) so the step badge sits on the bar's start
    Image CreateHoldTail()
    {
        Image tail = Instantiate(beatLinePrefab, stepContainer);
        tail.name = "HoldTail";
        tail.transform.SetAsFirstSibling();
        RectTransform r = tail.rectTransform;
        if (Horizontal)
        {
            r.anchorMin = r.anchorMax = new Vector2(0f, 0.5f);
            r.pivot = new Vector2(0f, 0.5f); // grows rightward (later) from the start beat
        }
        else
        {
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 0f);
            r.pivot = new Vector2(0.5f, 0f); // grows upward from the start beat
        }
        tail.raycastTarget = false;
        return tail;
    }

    Image CreateBeatLine()
    {
        Image line = Instantiate(beatLinePrefab, beatLineContainer);
        RectTransform r = line.rectTransform;
        if (Horizontal)
        {
            r.anchorMin = new Vector2(0f, 0f); // full lane height, positioned right from the left edge
            r.anchorMax = new Vector2(0f, 1f);
        }
        else
        {
            r.anchorMin = new Vector2(0f, 0f); // full lane width, positioned up from the bottom
            r.anchorMax = new Vector2(1f, 0f);
        }
        r.pivot = new Vector2(0.5f, 0.5f);
        line.raycastTarget = false;
        return line;
    }

    void RefreshProgress() => progress.text = $"{Ticket.judgedCount} / {Ticket.notes.Count}";

    static void Stretch(RectTransform r)
    {
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.one;
        r.offsetMin = r.offsetMax = Vector2.zero;
    }

    void OnValidate() => beatsPerMeasure = Mathf.Max(1, beatsPerMeasure);
}
