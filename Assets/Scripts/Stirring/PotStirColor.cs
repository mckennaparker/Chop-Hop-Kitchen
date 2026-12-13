using System.Collections.Generic;
using UnityEngine;

// Colors the SOUP (only the soup: put just the soup surface renderer in the list) by what's gone into it:
//   Water:   a fresh pot is clear water (see-through, if the soup material is transparent).
//   Pieces:  every ingredient piece that lands stains it a little toward that ingredient's color, so the soup
//            becomes the color of the recipe as its ingredients go in (a mix of everything added).
//   Stirred: stirring cooks it: the further through the stir note, the deeper and more opaque the color, and
//            fully "done" once the stir is completed.
// It stays that way until a waiter collects the soup; the pot then refills with clear water.
public class PotStirColor : MonoBehaviour
{
    [SerializeField] Conductor conductor;
    [Tooltip("Ingredients landing in it tint the soup; a waiter collecting from it refills it with water.")]
    [SerializeField] PotContents pot;
    [Tooltip("The soup renderer(s) to tint. Empty = this object's renderer. Don't add the pot itself.")]
    [SerializeField] List<Renderer> renderers = new();

    [Header("Colors")]
    [Tooltip("A fresh pot. Its alpha is used if the soup material is transparent.")]
    [SerializeField] Color waterColor = new(0.62f, 0.8f, 0.9f, 0.45f);
    [Tooltip("What stirring cooks the soup toward when no ingredients have gone in (a plain broth).")]
    [SerializeField] Color brothColor = new(0.95f, 0.68f, 0.1f, 1f);
    [Tooltip("How far each landed piece moves the soup from water toward the ingredients' color (0-1).")]
    [SerializeField, Range(0.01f, 1f)] float stainPerPiece = 0.14f;
    [Tooltip("Most the pieces alone can color the soup; stirring does the rest.")]
    [SerializeField, Range(0f, 1f)] float maxStain = 0.7f;
    [Tooltip("How much a piece's cut face (vs its skin) counts toward the color it gives.")]
    [SerializeField, Range(0f, 1f)] float fleshWeight = 0.6f;
    [Tooltip("Fully cooked soup is this much richer (more saturated, a little darker) than the plain ingredient mix.")]
    [SerializeField, Range(0f, 1f)] float cookedRichness = 0.35f;
    [Tooltip("Alpha of fully cooked soup.")]
    [SerializeField, Range(0f, 1f)] float cookedAlpha = 0.97f;

    [Header("Timing")]
    [Tooltip("How quickly the color follows (higher = snappier).")]
    [SerializeField, Min(0.1f)] float followSpeed = 4f;

    [SerializeField] bool showDebugLogs;

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");

    MaterialPropertyBlock block;
    int nextNote;          // index into Song.notes of the next stir note not yet started
    Note current;          // the stir note cooking this batch
    bool served;           // this batch has been collected: fresh water in the pot
    Vector3 mixSum;        // sum of the landed pieces' colors (linear rgb) in this batch
    int mixCount;
    float stain;           // 0..maxStain how colored the water is from the pieces
    float cooked;          // 0..1 how far the stirring has cooked it
    Color shownColor = new(-1f, 0f, 0f, 0f);
    Color shown;           // smoothed color on screen
    Judgement loggedResult;

    void Awake()
    {
        block = new MaterialPropertyBlock();
        if (renderers.Count == 0 && TryGetComponent(out Renderer own)) renderers.Add(own);
        renderers.RemoveAll(r => r == null);
        shown = waterColor;
        Apply(waterColor);
    }

    void OnEnable()
    {
        if (conductor != null) conductor.SongStarted += OnSongStarted;
        if (pot != null)
        {
            pot.Scooped += OnScooped;
            pot.PieceLanded += OnPieceLanded;
        }
    }

    void OnDisable()
    {
        if (conductor != null) conductor.SongStarted -= OnSongStarted;
        if (pot != null)
        {
            pot.Scooped -= OnScooped;
            pot.PieceLanded -= OnPieceLanded;
        }
    }

    // only empties a soup that's done; one the player is in the middle of stirring keeps cooking
    void OnScooped()
    {
        if (current != null && !current.judged) return;
        served = true;
        Refill();
    }

    void OnSongStarted()
    {
        nextNote = 0;
        current = null;
        served = false;
        Refill();
        shown = waterColor;
        Apply(waterColor);
    }

    void Refill()
    {
        mixSum = Vector3.zero;
        mixCount = 0;
        stain = 0f;
        cooked = 0f;
    }

    void OnPieceLanded(Transform piece)
    {
        if (!TryGetPieceColor(piece, out Color c)) return;
        if (served && (current == null || current.judged))
        {
            // the first piece of the next order into a freshly served pot
            served = false;
            Refill();
        }
        Color lin = c.linear;
        mixSum += new Vector3(lin.r, lin.g, lin.b);
        mixCount++;
        stain = Mathf.Min(maxStain, stain + stainPerPiece);
        if (showDebugLogs) Debug.Log($"PotStirColor: {piece.name} landed, soup is {stain:P0} stained toward {Mix}", this);
    }

    // a piece's color: its ingredient's cut face and skin, or failing that its renderer's color
    bool TryGetPieceColor(Transform piece, out Color color)
    {
        color = default;
        if (piece == null) return false;
        if (piece.TryGetComponent(out SlicePiece slice) && slice.Type != null)
        {
            color = Color.Lerp(slice.Type.skinColor, slice.Type.fleshColor, fleshWeight);
            return true;
        }
        if (piece.TryGetComponent(out Renderer r) && r.sharedMaterial != null)
        {
            Material m = r.sharedMaterial;
            if (m.HasProperty(BaseColorId)) { color = m.GetColor(BaseColorId); return true; }
            if (m.HasProperty(ColorId)) { color = m.GetColor(ColorId); return true; }
        }
        return false;
    }

    // the average color of everything that has gone into this batch (or plain broth)
    Color Mix
    {
        get
        {
            if (mixCount == 0) return brothColor;
            Vector3 avg = mixSum / mixCount;
            return new Color(avg.x, avg.y, avg.z, 1f).gamma;
        }
    }

    void Update()
    {
        if (conductor != null && conductor.Song != null && conductor.IsPlaying) FindCurrentNote();

        float target = current != null && !served ? conductor.HoldCoverage(current) : 0f;
        cooked = Mathf.Max(cooked, target); // cooking doesn't undo itself; a refill does

        Color recipe = Mix;
        Color rich = Rich(recipe);
        rich.a = 1f;
        // stained by the pieces, then cooked the rest of the way by the stirring
        float amount = Mathf.Clamp01(stain + (1f - stain) * cooked);
        Color c = Color.Lerp(waterColor, recipe, amount);
        c = Color.Lerp(c, rich, cooked * cookedRichness);
        c.a = Mathf.Lerp(waterColor.a, cookedAlpha, amount);

        // follow smoothly: quick to take color in, gentler going back to water
        float speed = c.a > shown.a ? followSpeed : followSpeed * 0.5f;
        shown = Color.Lerp(shown, c, 1f - Mathf.Exp(-speed * Time.deltaTime));
        Apply(shown);
        if (pot != null) pot.SoupTint = shown;

        if (showDebugLogs && current != null && current.result != loggedResult)
        {
            loggedResult = current.result;
            Debug.Log($"PotStirColor: stir beat {current.beat}: {current.result}, coverage {conductor.HoldCoverage(current):P0}", this);
        }
    }

    // a deeper, more saturated version of the color: cooked down
    static Color Rich(Color c)
    {
        Color.RGBToHSV(c, out float h, out float s, out float v);
        return Color.HSVToRGB(h, Mathf.Clamp01(s * 1.35f + 0.1f), v * 0.82f);
    }

    // the latest stir note that has started (a new one starts a new batch only after the last was served)
    void FindCurrentNote()
    {
        var notes = conductor.Song.notes;
        while (nextNote < notes.Count)
        {
            Note n = notes[nextNote];
            if (n.type != ActionType.Stir) { nextNote++; continue; }
            if (conductor.SongTime < n.time) break;
            if (current != null && current.ticket != n.ticket && served) Refill(); // fresh pot for this order
            current = n;
            served = false;
            nextNote++;
        }
    }

    void Apply(Color c)
    {
        if (Mathf.Abs(c.r - shownColor.r) + Mathf.Abs(c.g - shownColor.g) + Mathf.Abs(c.b - shownColor.b) + Mathf.Abs(c.a - shownColor.a) < 0.002f) return;
        shownColor = c;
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
