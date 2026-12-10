using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The menu the player sees before a song: pick a song, pick a difficulty, press Start. It loads that chart and
// music into the Conductor and starts it, hides itself while the song plays, and comes back when the song is over
// with the result (score, rank, best combo) so the next song can be picked straight away.
//
// The song and difficulty buttons are made at runtime from the Song Library (one per entry), as copies of
// Button Template. The last choice is remembered between sessions.
public class SongSelectMenu : MonoBehaviour
{
    [SerializeField] Conductor conductor;
    [SerializeField] ScoreKeeper score;
    [SerializeField] SongLibrary library;

    [Header("UI")]
    [Tooltip("Everything that hides while a song plays.")]
    [SerializeField] GameObject panel;
    [Tooltip("A button to copy for every song and difficulty (e.g. the VR template's List Item Button). Kept hidden.")]
    [SerializeField] GameObject buttonTemplate;
    [SerializeField] RectTransform songList;
    [SerializeField] RectTransform difficultyList;
    [SerializeField] TMP_Text difficultyDescription;
    [SerializeField] TMP_Text resultText;
    [SerializeField] Button startButton;
    [SerializeField] TMP_Text startLabel;

    [Header("Look")]
    [SerializeField] Color selectedColor = new(1f, 0.78f, 0.2f);
    [SerializeField] Color normalColor = Color.white;
    [Tooltip("Show the menu when the scene starts (off: only when opened from the options panel).")]
    [SerializeField] bool showOnStart = true;

    const string SongKey = "ChopHop.Song";
    const string DifficultyKey = "ChopHop.Difficulty";

    readonly List<(Button button, TMP_Text label, string text)> songButtons = new();
    readonly List<(Button button, TMP_Text label, string text, Color color)> difficultyButtons = new();
    readonly List<GameObject> difficultyItems = new();
    int song, difficulty;
    GameObject lastItem; // the root of the button MakeButton made last

    public bool IsOpen => panel != null && panel.activeSelf;

    void Awake()
    {
        if (buttonTemplate != null) buttonTemplate.SetActive(false);
        if (startButton != null) startButton.onClick.AddListener(StartSong);
        song = PlayerPrefs.GetInt(SongKey, 0);
        difficulty = PlayerPrefs.GetInt(DifficultyKey, 0);
        BuildSongButtons();
        SelectSong(song, keepDifficulty: true);
    }

    void Start()
    {
        if (showOnStart) Show(null);
        else if (panel != null) panel.SetActive(false);
    }

    void OnEnable()
    {
        if (conductor != null) conductor.SongEnded += OnSongEnded;
    }

    void OnDisable()
    {
        if (conductor != null) conductor.SongEnded -= OnSongEnded;
    }

    // ---- buttons

    // the options panel's "Start Game" / "Song select" button: stops a song in progress and opens the menu
    public void OpenMenu()
    {
        if (conductor != null && conductor.IsPlaying) conductor.StopSong(); // SongEnded opens it with the result
        else Show(null);
    }

    public void StartSong()
    {
        SongLibrary.Entry entry = CurrentSong;
        SongLibrary.Difficulty diff = CurrentDifficulty;
        if (conductor == null || entry == null || diff == null || diff.chart == null)
        {
            Debug.LogWarning("SongSelectMenu: nothing to play (check the Song Library).", this);
            return;
        }
        if (!conductor.LoadSong(diff.chart, entry.music)) return; // the chart's errors are already logged

        Debug.Log($"[Song] Playing {entry.title} ({diff.name}) at {System.DateTime.Now:HH:mm:ss}", this);
        if (panel != null) panel.SetActive(false);
        conductor.PlaySong();
    }

    // ---- showing

    void OnSongEnded() => Show(ResultSummary());

    void Show(string result)
    {
        if (panel != null) panel.SetActive(true);
        if (resultText != null)
        {
            resultText.text = result ?? "";
            resultText.gameObject.SetActive(!string.IsNullOrEmpty(result));
        }
        if (startLabel != null) startLabel.text = string.IsNullOrEmpty(result) ? "Start cooking!" : "Play again!";
    }

    string ResultSummary()
    {
        if (score == null) return "Song over!";
        SongLibrary.Entry entry = CurrentSong;
        SongLibrary.Difficulty diff = CurrentDifficulty;
        string what = entry != null && diff != null ? $"{entry.title} ({diff.name})" : "Song over";
        return $"{what}\n<size=130%><b>{score.Score:N0}</b></size>   Rank <b>{score.Rank}</b>   Accuracy {score.Accuracy:P0}\n" +
               $"Best combo {score.MaxCombo}   Perfect {score.Perfects}   Good {score.Goods}   Miss {score.Misses}";
    }

    // ---- choosing

    SongLibrary.Entry CurrentSong =>
        library != null && song >= 0 && song < library.songs.Count ? library.songs[song] : null;

    SongLibrary.Difficulty CurrentDifficulty
    {
        get
        {
            SongLibrary.Entry entry = CurrentSong;
            return entry != null && difficulty >= 0 && difficulty < entry.difficulties.Count ? entry.difficulties[difficulty] : null;
        }
    }

    void BuildSongButtons()
    {
        if (library == null) return;
        for (int i = 0; i < library.songs.Count; i++)
        {
            SongLibrary.Entry entry = library.songs[i];
            string text = string.IsNullOrEmpty(entry.artist) ? entry.title : $"{entry.title}\n<size=65%>{entry.artist}</size>";
            int index = i;
            var (button, label) = MakeButton(songList, text, () => SelectSong(index, keepDifficulty: false));
            if (button != null) songButtons.Add((button, label, text));
        }
    }

    void SelectSong(int index, bool keepDifficulty)
    {
        if (library == null || library.songs.Count == 0) return;
        song = Mathf.Clamp(index, 0, library.songs.Count - 1);
        PlayerPrefs.SetInt(SongKey, song);

        // the difficulty buttons belong to the song
        foreach (GameObject item in difficultyItems) if (item != null) Destroy(item);
        difficultyItems.Clear();
        difficultyButtons.Clear();
        SongLibrary.Entry entry = CurrentSong;
        for (int i = 0; i < entry.difficulties.Count; i++)
        {
            SongLibrary.Difficulty d = entry.difficulties[i];
            int di = i;
            var (button, label) = MakeButton(difficultyList, d.name, () => SelectDifficulty(di));
            if (button == null) continue;
            difficultyButtons.Add((button, label, d.name, d.color));
            difficultyItems.Add(lastItem);
        }

        for (int i = 0; i < songButtons.Count; i++) Mark(songButtons[i].label, songButtons[i].text, i == song, selectedColor);
        SelectDifficulty(keepDifficulty ? difficulty : Mathf.Min(difficulty, entry.difficulties.Count - 1));
    }

    void SelectDifficulty(int index)
    {
        SongLibrary.Entry entry = CurrentSong;
        if (entry == null || entry.difficulties.Count == 0) return;
        difficulty = Mathf.Clamp(index, 0, entry.difficulties.Count - 1);
        PlayerPrefs.SetInt(DifficultyKey, difficulty);
        PlayerPrefs.Save();

        for (int i = 0; i < difficultyButtons.Count; i++)
        {
            var d = difficultyButtons[i];
            Mark(d.label, d.text, i == difficulty, d.color == Color.white ? selectedColor : d.color);
        }
        if (difficultyDescription != null) difficultyDescription.text = CurrentDifficulty?.description ?? "";
    }

    void Mark(TMP_Text label, string text, bool selected, Color color)
    {
        if (label == null) return;
        label.text = selected ? $"<b>> {text} <</b>" : text;
        label.color = selected ? color : normalColor;
    }

    (Button, TMP_Text) MakeButton(RectTransform parent, string text, UnityEngine.Events.UnityAction onClick)
    {
        if (buttonTemplate == null || parent == null) return (null, null);
        GameObject item = Instantiate(buttonTemplate, parent);
        lastItem = item;
        item.name = $"Button ({text})";
        item.SetActive(true);
        Button button = item.GetComponentInChildren<Button>(true);
        if (button == null) return (null, null);
        TMP_Text label = ButtonLabel(item, button);
        button.onClick.RemoveAllListeners();
        button.onClick.AddListener(onClick);
        if (label != null)
        {
            label.text = text;
            label.richText = true;
        }
        return (button, label);
    }

    // the text on the button itself; any other text the template carries (a side caption) is hidden
    public static TMP_Text ButtonLabel(GameObject item, Button button)
    {
        TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
        foreach (TMP_Text t in item.GetComponentsInChildren<TMP_Text>(true))
            if (t != label) t.gameObject.SetActive(false);

        // the button takes the whole row now that the caption beside it is gone
        var rect = (RectTransform)button.transform;
        rect.anchorMin = new Vector2(0f, rect.anchorMin.y);
        rect.anchorMax = new Vector2(1f, rect.anchorMax.y);
        rect.offsetMin = new Vector2(0f, rect.offsetMin.y);
        rect.offsetMax = new Vector2(0f, rect.offsetMax.y);
        if (label != null)
        {
            // long names shrink to fit rather than spill over
            label.fontSizeMax = 30f;
            label.fontSizeMin = 14f;
            label.enableAutoSizing = true;
        }
        return label;
    }
}
