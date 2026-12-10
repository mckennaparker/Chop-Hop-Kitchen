using System;
using UnityEngine;

// Turns hits and misses into score, combo, multiplier and rank. No visuals; ScoreView and JudgementFeedback show it.
//
// Fever: every hit fills the fever meter (Perfects more than Goods) and it drains steadily, so it only tops out
// when the player strings hits together quickly; a miss empties it. When it's full, Fever Time starts for a
// set number of beats:
//   - every hit is worth Fever Point Multiplier times as much,
//   - nothing can break the combo: misses are forgiven (not counted, combo kept),
//   - doing actions freely (chopping air, extra swipes) scores a little bonus too: go wild.
//
// Rank is judged separately from the score, so the combo multiplier (which makes one miss cost a lot of points)
// doesn't decide it:
//   Accuracy = how well each note was hit: a Perfect is worth 1, a Good Good Credit, a miss 0 (misses forgiven
//              during fever don't count against it).
//   Combo    = the longest combo, as a share of the notes.
//   Grade    = Accuracy and Combo mixed by Combo Weight; the rank letter comes from it. S also needs no misses.
public class ScoreKeeper : MonoBehaviour
{
    [SerializeField] Conductor conductor;

    [Header("Points")]
    [SerializeField] int perfectPoints = 100;
    [SerializeField] int goodPoints = 50;

    [Header("Combo multiplier")]
    [SerializeField] int hitsPerMultiplierStep = 8; // multiplier doubles every N hits in a row: x1, x2, x4, x8
    [SerializeField] int maxMultiplier = 8;

    [Header("Rank")]
    [Tooltip("What a Good is worth toward accuracy (a Perfect is 1).")]
    [SerializeField, Range(0f, 1f)] float goodCredit = 0.75f;
    [Tooltip("How much the longest combo counts toward the grade (the rest is accuracy).")]
    [SerializeField, Range(0f, 1f)] float comboWeight = 0.2f;
    [Tooltip("Grade needed for S (with no misses), A, B, C and D. Below D is F.")]
    [SerializeField] float sGrade = 0.95f;
    [SerializeField] float aGrade = 0.88f;
    [SerializeField] float bGrade = 0.78f;
    [SerializeField] float cGrade = 0.68f;
    [SerializeField] float dGrade = 0.55f;

    [Header("Fever")]
    [SerializeField] bool feverEnabled = true;
    [Tooltip("How much of the fever meter a Perfect / Good fills (1 = all of it).")]
    [SerializeField, Range(0f, 1f)] float feverPerPerfect = 0.08f;
    [SerializeField, Range(0f, 1f)] float feverPerGood = 0.045f;
    [Tooltip("How much of the meter drains per second. Higher = the hits have to come faster to fill it.")]
    [SerializeField, Min(0f)] float feverDrainPerSecond = 0.08f;
    [Tooltip("The meter doesn't drain for this long after a hit.")]
    [SerializeField, Min(0f)] float feverDrainDelay = 0.6f;
    [Tooltip("How long Fever Time lasts (beats of the song).")]
    [SerializeField, Min(1f)] float feverBeats = 16f;
    [SerializeField, Min(1)] int feverPointMultiplier = 2;
    [Tooltip("Points (before multipliers) for an action during fever that didn't hit a note.")]
    [SerializeField, Min(0)] int freeActionPoints = 10;
    [Tooltip("Free action points are given at most this often (seconds), so flailing doesn't run away with it.")]
    [SerializeField, Min(0f)] float freeActionCooldown = 0.2f;

    public int Score { get; private set; }
    public int BaseScore { get; private set; }  // Score without the fever bonus (what accuracy and rank use)
    public int Combo { get; private set; }
    public int MaxCombo { get; private set; }
    public int Perfects { get; private set; }
    public int Goods { get; private set; }
    public int Misses { get; private set; }
    public int Forgiven { get; private set; }   // misses during fever
    public int LastBrokenCombo { get; private set; } // how long the combo was when a miss last broke it
    public int MaxPossibleScore { get; private set; } // every note Perfect, never breaking combo (no fever bonus)

    public int Multiplier => MultiplierFor(Combo);
    public int MaxMultiplier => maxMultiplier;
    int Judged => Perfects + Goods + Misses; // forgiven misses left out

    // 0..1 how well the notes so far were hit (Perfect = 1, Good = goodCredit, miss = 0)
    public float Accuracy => Judged > 0 ? (Perfects + Goods * goodCredit) / Judged : 0f;
    // 0..1 the longest combo as a share of the notes so far
    public float ComboShare => Judged > 0 ? Mathf.Clamp01((float)MaxCombo / Judged) : 0f;
    // 0..1 what the rank is based on
    public float Grade => Mathf.Lerp(Accuracy, ComboShare, comboWeight);

    // 0..1 how full the fever meter is (during fever: how much of it is left)
    public float FeverMeter { get; private set; }
    public bool InFever { get; private set; }
    public int FeverMultiplier => InFever ? feverPointMultiplier : 1;

    public string Rank =>
        Judged == 0 ? "-" :
        Misses == 0 && Grade >= sGrade ? "S" :
        Grade >= aGrade ? "A" :
        Grade >= bGrade ? "B" :
        Grade >= cGrade ? "C" :
        Grade >= dGrade ? "D" : "F";

    public event Action Changed;     // any value above changed
    public event Action ComboBroken; // a miss ended a combo of at least 1
    public event Action<Note, int> Scored;           // a hit and the points it was worth (all multipliers in)
    public event Action<Note, bool> Missed;          // a miss, and whether fever forgave it
    public event Action<int> MultiplierRaised;       // the new multiplier
    public event Action<ActionType, int> FreeActionScored; // an off-chart action during fever, and its points
    public event Action FeverStarted, FeverEnded;

    double feverEndsAt;     // song time
    float lastHitTime = -10f, lastFreeAction = -10f;

    void OnEnable()
    {
        if (conductor == null) return;
        conductor.SongStarted += ResetScore;
        conductor.NoteHit += OnHit;
        conductor.NoteMissed += OnMiss;
        conductor.ActionPerformed += OnAction;
    }

    void OnDisable()
    {
        if (conductor == null) return;
        conductor.SongStarted -= ResetScore;
        conductor.NoteHit -= OnHit;
        conductor.NoteMissed -= OnMiss;
        conductor.ActionPerformed -= OnAction;
    }

    int MultiplierFor(int combo)
    {
        int steps = Mathf.Min(combo / Mathf.Max(1, hitsPerMultiplierStep), 30);
        return Mathf.Min(maxMultiplier, 1 << steps);
    }

    void ResetScore()
    {
        Score = BaseScore = Combo = MaxCombo = Perfects = Goods = Misses = Forgiven = 0;
        FeverMeter = 0f;
        InFever = false;
        lastHitTime = lastFreeAction = -10f;

        // the multiplier applies using the combo going into each hit, same as OnHit
        MaxPossibleScore = 0;
        for (int i = 0; i < conductor.Song.notes.Count; i++)
            MaxPossibleScore += perfectPoints * MultiplierFor(i);

        Changed?.Invoke();
    }

    void OnHit(Note note, double delta)
    {
        bool perfect = note.result == Judgement.Perfect;
        int multiplier = Multiplier;
        int basePoints = (perfect ? perfectPoints : goodPoints) * multiplier;
        int points = basePoints * FeverMultiplier;
        BaseScore += basePoints;
        Score += points;
        if (perfect) Perfects++; else Goods++;

        Combo++;
        MaxCombo = Mathf.Max(MaxCombo, Combo);
        lastHitTime = Time.time;

        if (feverEnabled && !InFever)
        {
            FeverMeter = Mathf.Min(1f, FeverMeter + (perfect ? feverPerPerfect : feverPerGood));
            if (FeverMeter >= 1f) StartFever();
        }

        Scored?.Invoke(note, points);
        if (Multiplier > multiplier) MultiplierRaised?.Invoke(Multiplier);
        Changed?.Invoke();
    }

    void OnMiss(Note note)
    {
        if (InFever)
        {
            // fever: anything goes, the combo stays
            Forgiven++;
            Missed?.Invoke(note, true);
            Changed?.Invoke();
            return;
        }

        Misses++;
        bool broke = Combo > 0;
        if (broke) LastBrokenCombo = Combo;
        Combo = 0;
        FeverMeter = 0f;
        Missed?.Invoke(note, false);
        if (broke) ComboBroken?.Invoke();
        Changed?.Invoke();
    }

    // an action that didn't hit a note: during fever it still scores a little
    void OnAction(ActionType type, bool hit)
    {
        if (hit || !InFever || freeActionPoints <= 0) return;
        if (Time.time - lastFreeAction < freeActionCooldown) return;
        lastFreeAction = Time.time;
        int points = freeActionPoints * Multiplier * FeverMultiplier;
        Score += points;
        FreeActionScored?.Invoke(type, points);
        Changed?.Invoke();
    }

    void StartFever()
    {
        InFever = true;
        FeverMeter = 1f;
        feverEndsAt = conductor.SongTime + feverBeats * conductor.Song.SecondsPerBeat;
        FeverStarted?.Invoke();
    }

    void Update()
    {
        if (conductor == null || !conductor.IsPlaying || conductor.Song == null) return;

        if (InFever)
        {
            double length = feverBeats * conductor.Song.SecondsPerBeat;
            FeverMeter = Mathf.Clamp01((float)((feverEndsAt - conductor.SongTime) / length));
            if (conductor.SongTime >= feverEndsAt)
            {
                InFever = false;
                FeverMeter = 0f;
                FeverEnded?.Invoke();
                Changed?.Invoke();
            }
        }
        else if (FeverMeter > 0f && Time.time - lastHitTime > feverDrainDelay)
        {
            FeverMeter = Mathf.Max(0f, FeverMeter - feverDrainPerSecond * Time.deltaTime);
        }
    }
}
