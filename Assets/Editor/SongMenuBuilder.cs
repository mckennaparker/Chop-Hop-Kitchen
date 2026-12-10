using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

// Builds the song select menu into the open scene (and the Song Library, if there isn't one yet). Safe to re-run:
// it replaces the menu it made last time. The options panel's "Start Game" button is pointed at the menu.
//
// Menu: Chop Hop > UI > 5. Build Song Select Menu
public static class SongMenuBuilder
{
    const string MenuName = "Song Select";
    const string LibraryPath = "Assets/Songs/SongLibrary.asset";
    const string ButtonPrefab = "Assets/VRTemplateAssets/Prefabs/UI/List Item Button.prefab";

    static readonly Color Panel = new(0.1f, 0.09f, 0.08f, 0.92f);
    static readonly Color Paper = new(0.99f, 0.97f, 0.92f);
    static readonly Color Muted = new(0.78f, 0.74f, 0.68f);
    static readonly Color Accent = new(1f, 0.78f, 0.2f);

    static TMP_FontAsset font;

    [MenuItem("Chop Hop/UI/5. Build Song Select Menu")]
    public static void Build()
    {
        font = TMP_Settings.defaultFontAsset;
        SongLibrary library = GetOrCreateLibrary();
        var buttonPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ButtonPrefab);
        if (buttonPrefab == null) { Debug.LogError($"SongMenuBuilder: no button prefab at {ButtonPrefab}"); return; }

        GameObject old = GameObject.Find(MenuName);
        if (old) Undo.DestroyObjectImmediate(old);

        var root = new GameObject(MenuName);
        Undo.RegisterCreatedObjectUndo(root, "Create song select menu");
        var menu = root.AddComponent<SongSelectMenu>();

        // the canvas, a little over a meter in front of the player at about eye height, facing them
        var canvasGo = new GameObject("Menu Canvas", typeof(RectTransform));
        canvasGo.layer = LayerMask.NameToLayer("UI");
        canvasGo.transform.SetParent(root.transform, false);
        var canvasRect = (RectTransform)canvasGo.transform;
        canvasRect.sizeDelta = new Vector2(980, 860);
        canvasRect.position = new Vector3(0f, 1.4f, 1.0f);
        canvasRect.rotation = Quaternion.identity;
        canvasRect.localScale = Vector3.one * 0.001f;
        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = Camera.main;
        canvas.sortingOrder = 10;
        canvasGo.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = 4;
        canvasGo.AddComponent<GraphicRaycaster>();
        canvasGo.AddComponent<UnityEngine.XR.Interaction.Toolkit.UI.TrackedDeviceGraphicRaycaster>();

        Sprite rounded = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Art/UI/Rounded.png");
        Image bg = Img("Background", canvasRect, rounded, Panel);
        bg.type = Image.Type.Sliced;
        bg.pixelsPerUnitMultiplier = 1f;
        Stretch(bg.rectTransform);

        TMP_Text title = Txt("Title", canvasRect, "Chop Hop Kitchen", 72, Accent, FontStyles.Bold);
        Place(title.rectTransform, new Vector2(0.5f, 1), new Vector2(0, -28), new Vector2(900, 86));
        TMP_Text subtitle = Txt("Subtitle", canvasRect, "Pick a song and a difficulty", 32, Muted, FontStyles.Italic);
        Place(subtitle.rectTransform, new Vector2(0.5f, 1), new Vector2(0, -112), new Vector2(900, 40));

        // two columns: songs on the left, difficulties on the right
        RectTransform songList = Column(canvasRect, "Songs", -240f);
        RectTransform difficultyList = Column(canvasRect, "Difficulty", 240f);
        TMP_Text description = Txt("Difficulty Description", canvasRect, "", 26, Muted, FontStyles.Italic);
        Place(description.rectTransform, new Vector2(0.5f, 1), new Vector2(240, -470), new Vector2(420, 70));
        description.textWrappingMode = TextWrappingModes.Normal;

        TMP_Text result = Txt("Result", canvasRect, "", 30, Paper, FontStyles.Normal);
        Place(result.rectTransform, new Vector2(0.5f, 0), new Vector2(0, 135), new Vector2(920, 140));
        result.textWrappingMode = TextWrappingModes.Normal;
        result.gameObject.SetActive(false);

        // the button every song / difficulty button is copied from, hidden
        var template = (GameObject)PrefabUtility.InstantiatePrefab(buttonPrefab, canvasRect);
        template.name = "Button Template";
        ClearPersistentListeners(template);
        template.SetActive(false);

        var start = (GameObject)PrefabUtility.InstantiatePrefab(buttonPrefab, canvasRect);
        start.name = "Start Button";
        ClearPersistentListeners(start);
        var startRect = (RectTransform)start.transform;
        startRect.anchorMin = startRect.anchorMax = new Vector2(0.5f, 0f);
        startRect.pivot = new Vector2(0.5f, 0f);
        startRect.anchoredPosition = new Vector2(0, 50);
        startRect.localScale = Vector3.one * 1.25f;
        TMP_Text startLabel = SongSelectMenu.ButtonLabel(start, start.GetComponentInChildren<Button>(true));
        if (startLabel) startLabel.text = "Start cooking!";

        var so = new SerializedObject(menu);
        so.FindProperty("conductor").objectReferenceValue = Object.FindFirstObjectByType<Conductor>(FindObjectsInactive.Include);
        so.FindProperty("score").objectReferenceValue = Object.FindFirstObjectByType<ScoreKeeper>(FindObjectsInactive.Include);
        so.FindProperty("library").objectReferenceValue = library;
        so.FindProperty("panel").objectReferenceValue = canvasGo;
        so.FindProperty("buttonTemplate").objectReferenceValue = template;
        so.FindProperty("songList").objectReferenceValue = songList;
        so.FindProperty("difficultyList").objectReferenceValue = difficultyList;
        so.FindProperty("difficultyDescription").objectReferenceValue = description;
        so.FindProperty("resultText").objectReferenceValue = result;
        so.FindProperty("startButton").objectReferenceValue = start.GetComponentInChildren<Button>(true);
        so.FindProperty("startLabel").objectReferenceValue = startLabel;
        so.ApplyModifiedPropertiesWithoutUndo();

        PointOptionsButtonAtMenu(menu);

        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        EditorSceneManager.SaveOpenScenes();
        Debug.Log("SongMenuBuilder: song select menu built.");
    }

    static SongLibrary GetOrCreateLibrary()
    {
        var library = AssetDatabase.LoadAssetAtPath<SongLibrary>(LibraryPath);
        if (library != null) return library;

        library = ScriptableObject.CreateInstance<SongLibrary>();
        const string dir = "Assets/Songs/Pizzatron 3000";
        library.songs.Add(new SongLibrary.Entry
        {
            title = "Pizzatron 3000",
            artist = "",
            music = AssetDatabase.LoadAssetAtPath<AudioClip>($"{dir}/Pizzatron 3000.wav"),
            difficulties =
            {
                new SongLibrary.Difficulty
                {
                    name = "Easy", chart = AssetDatabase.LoadAssetAtPath<TextAsset>($"{dir}/Pizzatron Easy.json"),
                    description = "Simple pizzas, chops on the beat, long stirs and breaks to breathe.",
                    color = new Color(0.45f, 0.9f, 0.5f),
                },
                new SongLibrary.Difficulty
                {
                    name = "Normal", chart = AssetDatabase.LoadAssetAtPath<TextAsset>($"{dir}/Pizzatron Normal.json"),
                    description = "The standard menu: steady chopping and soups.",
                    color = new Color(1f, 0.78f, 0.2f),
                },
                new SongLibrary.Difficulty
                {
                    name = "Hard", chart = AssetDatabase.LoadAssetAtPath<TextAsset>($"{dir}/Pizzatron Hard.json"),
                    description = "Off-beat chops, Supreme pizzas, longer stirs and no breaks.",
                    color = new Color(1f, 0.35f, 0.3f),
                },
            },
        });
        AssetDatabase.CreateAsset(library, LibraryPath);
        AssetDatabase.SaveAssets();
        return library;
    }

    // "Start Game" in the options panel now opens the song select menu (and stops a song in progress)
    static void PointOptionsButtonAtMenu(SongSelectMenu menu)
    {
        GameObject content = GameObject.Find("Spatial Panel Scroll/Scroll View/Viewport/Content");
        if (content == null) return;
        foreach (Button button in content.GetComponentsInChildren<Button>(true))
        {
            bool isStart = false;
            for (int i = 0; i < button.onClick.GetPersistentEventCount(); i++)
                if (button.onClick.GetPersistentMethodName(i) is "StartSong" or "OpenMenu") isStart = true;
            if (!isStart) continue;

            for (int i = button.onClick.GetPersistentEventCount() - 1; i >= 0; i--)
                UnityEventTools.RemovePersistentListener(button.onClick, i);
            UnityEventTools.AddVoidPersistentListener(button.onClick, menu.OpenMenu);
            TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
            if (label) { label.text = "Song select"; EditorUtility.SetDirty(label); }
            EditorUtility.SetDirty(button);
        }
    }

    static void ClearPersistentListeners(GameObject go)
    {
        foreach (Button b in go.GetComponentsInChildren<Button>(true))
            for (int i = b.onClick.GetPersistentEventCount() - 1; i >= 0; i--)
                UnityEventTools.RemovePersistentListener(b.onClick, i);
    }

    static RectTransform Column(RectTransform canvas, string heading, float x)
    {
        TMP_Text h = Txt($"{heading} Heading", canvas, heading.ToUpperInvariant(), 34, Paper, FontStyles.Bold);
        Place(h.rectTransform, new Vector2(0.5f, 1), new Vector2(x, -178), new Vector2(420, 44));

        var list = new GameObject($"{heading} List", typeof(RectTransform));
        list.layer = canvas.gameObject.layer;
        var rt = (RectTransform)list.transform;
        rt.SetParent(canvas, false);
        Place(rt, new Vector2(0.5f, 1), new Vector2(x, -232), new Vector2(420, 260));
        var layout = list.AddComponent<VerticalLayoutGroup>();
        layout.spacing = 14;
        layout.childAlignment = TextAnchor.UpperCenter;
        layout.childControlWidth = layout.childControlHeight = false;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;
        return rt;
    }

    static Image Img(string name, Transform parent, Sprite sprite, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);
        var img = go.AddComponent<Image>();
        img.sprite = sprite;
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    static TMP_Text Txt(string name, Transform parent, string text, float size, Color color, FontStyles style)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);
        var t = go.AddComponent<TextMeshProUGUI>();
        t.font = font;
        t.text = text;
        t.fontSize = size;
        t.color = color;
        t.fontStyle = style;
        t.alignment = TextAlignmentOptions.Center;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.raycastTarget = false;
        return t;
    }

    // anchored at a point of the parent, pivot at its top (or bottom for bottom anchors)
    static void Place(RectTransform rt, Vector2 anchor, Vector2 pos, Vector2 size)
    {
        rt.anchorMin = rt.anchorMax = anchor;
        rt.pivot = new Vector2(0.5f, anchor.y);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
    }

    static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
    }
}
