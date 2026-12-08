using System.Collections.Generic;
using UnityEngine;

// Colors the SOUP (only the soup: put just the soup surface renderer in the list) by how well the current
// stir note is going: it starts brown and cooks toward a deep golden yellow as the player stirs through the
// note (following how much of the note they've stirred), and is fully golden once the stir is completed.
// It stays golden until a waiter collects the soup; the pot then refills with fresh (brown) soup. Ingredients
// landing in the pot don't change it.
public class PotStirColor : MonoBehaviour
{
    [SerializeField] Conductor conductor;
    [Tooltip("When a waiter collects soup from this pot, the soup goes back to raw.")]
    [SerializeField] PotContents pot;
    [Tooltip("The soup renderer(s) to tint. Empty = this object's renderer. Don't add the pot itself.")]
    [SerializeField] List<Renderer> renderers = new();

    [Header("Colors")]
    [Tooltip("Uncooked soup.")]
    [SerializeField] Color rawColor = new(0.36f, 0.22f, 0.11f);
    [Tooltip("Fully stirred soup.")]
    [SerializeField] Color cookedColor = new(0.95f, 0.68f, 0.1f);

    [Header("Timing")]
    [Tooltip("Beats before a stir note's start that the soup starts following it.")]
    [SerializeField, Min(0f)] float resetBeats = 0f;
    [Tooltip("How quickly the color follows the stirring (higher = snappier).")]
    [SerializeField, Min(0.1f)] float followSpeed = 4f;

    [SerializeField] bool showDebugLogs;

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");

    MaterialPropertyBlock block;
    int nextNote;         // index into Song.notes of the next stir note not yet started
    Note current;         // the stir note the soup is showing
    bool served;          // the soup cooked by `current` has been collected: fresh soup in the pot
    float cooked, shown = -1f;
    Judgement loggedResult;

    void Awake()
    {
        block = new MaterialPropertyBlock();
        if (renderers.Count == 0 && TryGetComponent(out Renderer own)) renderers.Add(own);
        renderers.RemoveAll(r => r == null);
        Apply(0f);
    }

    void OnEnable()
    {
        if (conductor != null) conductor.SongStarted += OnSongStarted;
        if (pot != null) pot.Scooped += OnScooped;
    }

    void OnDisable()
    {
        if (conductor != null) conductor.SongStarted -= OnSongStarted;
        if (pot != null) pot.Scooped -= OnScooped;
    }

    // only resets a soup that's done; one the player is in the middle of stirring keeps cooking
    void OnScooped()
    {
        if (current == null || current.judged) served = true;
    }

    void OnSongStarted()
    {
        nextNote = 0;
        current = null;
        served = false;
        cooked = 0f;
        Apply(0f);
    }

    void Update()
    {
        if (conductor != null && conductor.Song != null && conductor.IsPlaying) FindCurrentNote();

        float target = current != null && !served ? conductor.HoldCoverage(current) : 0f;
        // cooks up quickly; going back to raw (a new batch) is a gentler fade
        float speed = target > cooked ? followSpeed : followSpeed * 0.5f;
        cooked = Mathf.Lerp(cooked, target, 1f - Mathf.Exp(-speed * Time.deltaTime));
        if (Mathf.Abs(cooked - target) < 0.002f) cooked = target;
        Apply(cooked);

        if (showDebugLogs && current != null && current.result != loggedResult)
        {
            loggedResult = current.result;
            Debug.Log($"PotStirColor: stir beat {current.beat}: {current.result}, coverage {conductor.HoldCoverage(current):P0}", this);
        }
    }

    // the latest stir note that's coming up (within resetBeats) or has started
    void FindCurrentNote()
    {
        var notes = conductor.Song.notes;
        double resetLead = resetBeats * conductor.Song.SecondsPerBeat;
        while (nextNote < notes.Count)
        {
            Note n = notes[nextNote];
            if (n.type != ActionType.Stir) { nextNote++; continue; }
            if (conductor.SongTime < n.time - resetLead) break;
            current = n; // cooks with this note from here on
            served = false;
            nextNote++;
        }
    }

    void Apply(float amount)
    {
        if (Mathf.Abs(amount - shown) < 0.001f) return;
        shown = amount;
        Color c = Color.Lerp(rawColor, cookedColor, amount);
        foreach (Renderer r in renderers)
        {
            if (r == null) continue;
            r.GetPropertyBlock(block);
            block.SetColor(BaseColorId, c);
            block.SetColor(ColorId, c);
            r.SetPropertyBlock(block);
        }
    }
}
