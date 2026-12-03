using System.Collections.Generic;
using UnityEngine;

// Colors the pot by the state of the current stir (hold) note:
//   grey   - the stir note is due and the player isn't stirring (or they dropped / missed it)
//   yellow -> green - the player is stirring through the note: one smooth ramp from the start color
//            (yellow) to the completed color (green), following how far through the note they are
//   green  - the note was completed
// Outside stir notes the renderers show their own materials.
public class PotStirColor : MonoBehaviour
{
    [SerializeField] Conductor conductor;
    [Tooltip("Renderers to tint. Empty = this object's renderer.")]
    [SerializeField] List<Renderer> renderers = new();

    [Header("Colors")]
    [SerializeField] Color missingGrey = new(0.45f, 0.45f, 0.45f);
    [Tooltip("Color at the start of a stir note. While stirring it ramps to Completed Green by the note's end.")]
    [SerializeField] Color holdingYellow = new(0.95f, 0.8f, 0.05f);
    [SerializeField] Color completedGreen = new(0.05f, 0.8f, 0.15f);

    [Header("Timing")]
    [Tooltip("Beats before a stir note's start that the pot turns grey, as a cue to start stirring. 0 = only once it's due.")]
    [SerializeField, Min(0f)] float cueBeats = 1f;
    [Tooltip("Seconds the result (green / grey) stays after the note ends.")]
    [SerializeField, Min(0f)] float resultHoldTime = 0.6f;

    [SerializeField] bool showDebugLogs;

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");

    MaterialPropertyBlock block;
    int nextNote;          // index into Song.notes; every stir note before it is over
    Color? shownColor;     // null = original materials
    Note loggedNote;
    HoldState loggedState;
    Judgement loggedResult;

    void Awake()
    {
        block = new MaterialPropertyBlock();
        if (renderers.Count == 0 && TryGetComponent(out Renderer own)) renderers.Add(own);
        renderers.RemoveAll(r => r == null);
        Show(null);
    }

    void OnEnable()
    {
        if (conductor != null) conductor.SongStarted += OnSongStarted;
    }

    void OnDisable()
    {
        if (conductor != null) conductor.SongStarted -= OnSongStarted;
        Show(null);
    }

    void OnSongStarted() => nextNote = 0;

    void Update()
    {
        if (conductor == null || conductor.Song == null || !conductor.IsPlaying)
        {
            Show(null);
            return;
        }

        Note note = CurrentStirNote();
        Show(note != null ? ColorFor(note) : null);
        LogChanges(note);
    }

    // the stir note whose cue has begun and whose result hasn't faded yet
    Note CurrentStirNote()
    {
        var notes = conductor.Song.notes;
        double now = conductor.SongTime;

        while (nextNote < notes.Count &&
               (notes[nextNote].type != ActionType.Stir || now > notes[nextNote].endTime + resultHoldTime))
            nextNote++;

        if (nextNote >= notes.Count) return null;

        Note note = notes[nextNote];
        double cueStart = note.time - cueBeats * conductor.Song.SecondsPerBeat;
        return now >= cueStart ? note : null;
    }

    Color? ColorFor(Note note)
    {
        if (note.judged)
            return note.result == Judgement.Miss ? missingGrey : completedGreen;

        if (note.holdState == HoldState.Holding)
            return Color.Lerp(holdingYellow, completedGreen, conductor.HoldProgress(note));

        return missingGrey; // due (or about to be) and not being stirred
    }

    void Show(Color? color)
    {
        if (color == shownColor && block != null) return;
        shownColor = color;

        foreach (Renderer r in renderers)
        {
            if (r == null) continue;
            if (color is Color c)
            {
                r.GetPropertyBlock(block);
                block.SetColor(BaseColorId, c);
                block.SetColor(ColorId, c);
                r.SetPropertyBlock(block);
            }
            else
            {
                r.SetPropertyBlock(null); // back to the material's own color
            }
        }
    }

    void LogChanges(Note note)
    {
        if (!showDebugLogs || note == null) return;
        if (note == loggedNote && note.holdState == loggedState && note.result == loggedResult) return;
        loggedNote = note;
        loggedState = note.holdState;
        loggedResult = note.result;
        Debug.Log($"PotStirColor: stir beat {note.beat}-{note.endBeat}: {note.holdState} {note.result}", this);
    }
}
