using UnityEngine;
using UnityEngine.InputSystem;

// Test charts without a headset: Space / J = chop, hold K = stir, L = plate,
// Left / Right arrow = chop swipe that way, F = flip, G = smack, H = flick (judged only: nothing moves).
// Also logs every judgement to the console. Remove from the scene for real play.
public class DebugKeyboardInput : MonoBehaviour
{
    [SerializeField] Conductor conductor;
    [SerializeField] bool logJudgements = true;

    void OnEnable()
    {
        if (conductor == null) return;
        conductor.NoteHit += LogHit;
        conductor.NoteMissed += LogMiss;
        conductor.HoldStarted += LogHoldStart;
        conductor.TicketFinished += LogTicket;
    }

    void OnDisable()
    {
        if (conductor == null) return;
        conductor.NoteHit -= LogHit;
        conductor.NoteMissed -= LogMiss;
        conductor.HoldStarted -= LogHoldStart;
        conductor.TicketFinished -= LogTicket;
    }

    void Update()
    {
        Keyboard kb = Keyboard.current;
        if (kb == null || conductor == null) return;

        if (kb.spaceKey.wasPressedThisFrame || kb.jKey.wasPressedThisFrame) Press(ActionType.Chop);
        if (kb.kKey.isPressed) conductor.HoldAction(ActionType.Stir); // stir is a hold note: keep K down for its length
        if (kb.lKey.wasPressedThisFrame) Press(ActionType.Plate);
        if (kb.fKey.wasPressedThisFrame) Press(ActionType.Flip);
        if (kb.gKey.wasPressedThisFrame) Press(ActionType.Smack);
        if (kb.hKey.wasPressedThisFrame) Press(ActionType.Flick);

        if (kb.leftArrowKey.wasPressedThisFrame) Press(ActionType.ChopSwipe, SwipeDirection.Left);
        if (kb.rightArrowKey.wasPressedThisFrame) Press(ActionType.ChopSwipe, SwipeDirection.Right);
    }

    void Press(ActionType type, SwipeDirection direction = SwipeDirection.None)
    {
        string what = direction == SwipeDirection.None ? type.ToString() : $"{type} {direction}";
        if (!conductor.RegisterAction(type, direction) && logJudgements)
            Debug.Log($"[{conductor.SongTime:F3}s] {what} pressed, no {what} note in window");
    }

    void LogHit(Note note, double delta)
    {
        if (logJudgements)
            Debug.Log($"[{conductor.SongTime:F3}s] HIT  {Describe(note)} beat {note.beat} ({delta * 1000:+0;-0;0} ms)");
    }

    void LogHoldStart(Note note)
    {
        if (logJudgements)
            Debug.Log($"[{conductor.SongTime:F3}s] HOLD {note.type} beat {note.beat}-{note.endBeat} started");
    }

    void LogMiss(Note note)
    {
        if (logJudgements)
            Debug.Log($"[{conductor.SongTime:F3}s] MISS {Describe(note)} beat {note.beat}");
    }

    static string Describe(Note note) => note.IsSwipe ? $"{note.type} {note.direction}" : note.type.ToString();

    void LogTicket(Ticket t)
    {
        if (logJudgements)
            Debug.Log($"Ticket #{t.id} {t.recipe.name} done: {t.hits}/{t.notes.Count} hit");
    }
}
