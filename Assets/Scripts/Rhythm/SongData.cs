using System.Collections.Generic;

// Runtime song data, built from a Chart by ChartLoader.
// Deliberately NOT [Serializable]: Unity must never try to serialize/restore these
// (that would silently drop Note.ticket and the parsed times on a domain reload).

public enum ActionType { Chop, Stir, Plate }

public enum TicketState { Hidden, Queued, Active, Done }

public enum Judgement { None, Perfect, Good, Miss }

// progress of a hold (long) note; tap notes stay Waiting
public enum HoldState { Waiting, Holding, Done }

public static class ActionTypeExtensions
{
    // held actions are long notes: started on the note's beat and kept up until its end
    public static bool IsHold(this ActionType type) => type == ActionType.Stir;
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

    public bool IsHold => endTime > time;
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
}
