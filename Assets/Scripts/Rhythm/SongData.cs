using System.Collections.Generic;

// Runtime song data, built from a Chart by ChartLoader.
// Deliberately NOT [Serializable]: Unity must never try to serialize/restore these
// (that would silently drop Note.ticket and the parsed times on a domain reload).

// Append new actions at the end: the values are stored by number in assets (e.g. ActionStyles).
public enum ActionType { Chop, Stir, Plate, ChopSwipe }

// which way a swipe action sends the ingredients (as the player sees it, facing the cutting board):
// Left = toward the pot, Right = toward the plating station
public enum SwipeDirection { None, Left, Right }

public enum TicketState { Hidden, Queued, Active, Done }

// how a finished order is served, decided by its last step:
//   Pot   = ends with a stir: a waiter scoops a bowl of soup out of the pot
//   Plate = ends with a chop swipe to the right: a waiter takes the dish off the plating station
public enum ServeKind { None, Pot, Plate }

public enum Judgement { None, Perfect, Good, Miss }

// progress of a hold (long) note; tap notes stay Waiting
public enum HoldState { Waiting, Holding, Done }

public static class ActionTypeExtensions
{
    // held actions are long notes: started on the note's beat and kept up until its end
    public static bool IsHold(this ActionType type) => type == ActionType.Stir;

    // swipes are single-moment (tap) notes that also carry a direction
    public static bool IsSwipe(this ActionType type) => type == ActionType.ChopSwipe;
}

public class Song
{
    public double bpm;
    public List<Note> notes = new();     // every note in the song, sorted by time (used for judging)
    public List<Ticket> tickets = new(); // one per order, sorted by start time (used for visuals)

    public double SecondsPerBeat => 60.0 / bpm;

    // clears all judging progress so the song can be replayed
    public void ResetProgress()
    {
        foreach (Note note in notes)
        {
            note.judged = false;
            note.result = Judgement.None;
            note.delta = 0;
            note.holdState = HoldState.Waiting;
            note.holdCovered = 0;
            note.holdCoveredUntil = double.NegativeInfinity;
            note.holdJoined = false;
        }
        foreach (Ticket t in tickets)
        {
            t.state = TicketState.Hidden;
            t.hits = t.misses = t.judgedCount = 0;
        }
    }
}

public class Note
{
    public ActionType type;
    public double beat;   // absolute beat in the song
    public double time;   // seconds from song start
    public double endBeat;   // == beat for tap notes; later for hold notes
    public double endTime;   // seconds; == time for tap notes
    public bool judged;   // already hit or missed
    public Judgement result; // set when judged
    public double delta;  // seconds off the beat when hit (+ = late)
    public Ticket ticket; // order this note belongs to
    public HoldState holdState; // hold notes only
    public double holdCovered;      // hold notes: seconds of the note the action was performed for
    public double holdCoveredUntil; // hold notes: song time counted up to
    public bool holdJoined;         // hold notes: the player has started it at some point
    public SwipeDirection direction; // swipe notes only; None for everything else
    public double earlyWindow, lateWindow; // tap notes: seconds before / after `time` it can be hit (set by the Conductor)

    public bool IsHold => endTime > time;
    public bool IsSwipe => type.IsSwipe();
    public double Duration => endTime - time;
}

// runtime instance of an Order: the notes it spawned plus progress for the UI
public class Ticket
{
    public int id;                    // 1-based, in play order
    public Recipe recipe;
    public List<Note> notes = new();  // sorted by time
    public double startTime, endTime; // seconds; first note's start and last note's end
    public TicketState state;
    public int hits, misses, judgedCount;
    public bool IsFinished => judgedCount == notes.Count;

    public Note finalNote;  // the step that completes the recipe (the last to end)
    public ServeKind serve; // from finalNote; None if the recipe doesn't end in a way that can be served

    // the last step to end decides how the order is served
    public void FindFinish()
    {
        finalNote = null;
        foreach (Note n in notes)
            if (finalNote == null || n.endTime > finalNote.endTime || (n.endTime == finalNote.endTime && n.time >= finalNote.time))
                finalNote = n;

        serve = finalNote == null ? ServeKind.None
              : finalNote.type == ActionType.Stir ? ServeKind.Pot
              : finalNote.type == ActionType.ChopSwipe && finalNote.direction == SwipeDirection.Right ? ServeKind.Plate
              : ServeKind.None;
    }
}
