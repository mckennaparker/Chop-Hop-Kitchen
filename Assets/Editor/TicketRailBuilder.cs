using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

// Builds the two A/B ticket rail designs and wires them into the open scene. Safe to re-run: it rebuilds
// the prefabs and replaces the variant rails it made last time.
//
//   A "Big Lane"  — the vertical lane, scaled up: icon badges, big labels, a glowing hit zone, and the next
//                   step grows as it reaches the line.
//   B "Now Card"  — a horizontal track (steps slide left into a hit ring) next to a big card that shows the
//                   next action, where it goes, and a ring that fills up as it comes due.
//   C "Combo"     — A's vertical lane with B's Now card beside it, level with the hit line: the lane shows
//                   what's coming, the card shouts what to do next. The default.
//
// Menu: Chop Hop > UI > Build Everything (or the numbered steps individually).
public static class TicketRailBuilder
{
    const string ArtDir = "Assets/Art/UI";
    const string PrefabDir = "Assets/Prefabs/UI";
    const string VariantAName = "TicketRail A (Big Lane)";
    const string VariantBName = "TicketRail B (Now Card)";
    const string VariantCName = "TicketRail C (Combo)";
    const int DefaultVariant = 2; // C
    const string OriginalName = "TicketRail (original)";

    static readonly Color Paper = new(0.99f, 0.97f, 0.92f);
    static readonly Color Ink = new(0.13f, 0.12f, 0.11f);
    static readonly Color Muted = new(0.40f, 0.38f, 0.35f);
    static readonly Color Good = new(0.25f, 0.68f, 0.33f);
    static readonly Color Bad = new(0.85f, 0.25f, 0.25f);
    static readonly Color Glow = new(1f, 0.78f, 0.2f, 0.3f);

    static Sprite circle, ring, rounded, check, cross;
    static TMP_FontAsset font;

    [MenuItem("Chop Hop/UI/Build Everything")]
    public static void BuildEverything()
    {
        ImportArt();
        BuildPrefabs();
        SetUpScene();
    }

    // ---------------------------------------------------------------- art + action icons

    [MenuItem("Chop Hop/UI/1. Import Art and Assign Action Icons")]
    public static void ImportArt()
    {
        foreach (string file in Directory.GetFiles(ArtDir, "*.png"))
        {
            string path = file.Replace('\\', '/');
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            if (importer == null) continue;
            bool boardTexture = Path.GetFileName(path).StartsWith("Board");
            importer.textureType = boardTexture ? TextureImporterType.Default : TextureImporterType.Sprite;
            if (!boardTexture) importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = true; // world-space UI seen at a distance in VR
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Trilinear;
            if (path.EndsWith("Rounded.png")) importer.spriteBorder = new Vector4(30, 30, 30, 30);
            importer.SaveAndReimport();
        }

        MakeBoardMaterial("BoardChevron", "BoardChevron.png");
        MakeBoardMaterial("BoardArrow", "BoardArrow.png");

        // give every action a real pictogram, and point the player toward the side stations
        var styles = AssetDatabase.LoadAssetAtPath<ActionStyles>("Assets/Settings/ActionStyles.asset");
        var so = new SerializedObject(styles);
        SerializedProperty entries = so.FindProperty("entries");
        for (int i = 0; i < entries.arraySize; i++)
        {
            SerializedProperty e = entries.GetArrayElementAtIndex(i);
            var type = (ActionType)e.FindPropertyRelative("type").intValue;
            e.FindPropertyRelative("icon").objectReferenceValue = type switch
            {
                ActionType.Chop => LoadSprite("IconChop"),
                ActionType.Stir => LoadSprite("IconStir"),
                ActionType.Plate => LoadSprite("IconPlate"),
                ActionType.ChopSwipe => LoadSprite("IconSwipe"),
                _ => e.FindPropertyRelative("icon").objectReferenceValue,
            };
            SerializedProperty station = e.FindPropertyRelative("station");
            if (type == ActionType.Stir) station.stringValue = "← Stove";
            if (type == ActionType.Plate) station.stringValue = "Plating →";
        }
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(styles);
        AssetDatabase.SaveAssets();
    }

    static void MakeBoardMaterial(string name, string texture)
    {
        string path = $"{ArtDir}/{name}.mat";
        if (!File.Exists(path)) AssetDatabase.CopyAsset("Assets/Art/Swipe/SwipeTrail.mat", path); // URP particles unlit, alpha blended
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{ArtDir}/{texture}"));
        mat.SetColor("_BaseColor", Color.white);
        EditorUtility.SetDirty(mat);
    }

    static Sprite LoadSprite(string name) => AssetDatabase.LoadAssetAtPath<Sprite>($"{ArtDir}/{name}.png");

    static void LoadShared()
    {
        circle = LoadSprite("Circle");
        ring = LoadSprite("Ring");
        rounded = LoadSprite("Rounded");
        check = LoadSprite("IconCheck");
        cross = LoadSprite("IconX");
        font = TMP_Settings.defaultFontAsset;
    }

    // ---------------------------------------------------------------- prefabs

    [MenuItem("Chop Hop/UI/2. Build Ticket Prefabs (A + B + C)")]
    public static void BuildPrefabs()
    {
        LoadShared();
        Image beatLine = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabDir}/BeatLine.prefab").GetComponent<Image>();

        Image chipA = SavePrefab(BuildChip(64, 11), "IconChip_A").GetComponent<Image>();
        Image chipB = SavePrefab(BuildChip(58, 10), "IconChip_B").GetComponent<Image>();
        StepView stepA = SavePrefab(BuildStepA(), "Step_A").GetComponent<StepView>();
        StepView stepB = SavePrefab(BuildStepB(), "Step_B").GetComponent<StepView>();
        SavePrefab(BuildTicketA(chipA, stepA, beatLine), "Ticket_A");
        SavePrefab(BuildTicketB(chipB, stepB, beatLine), "Ticket_B");
        SavePrefab(BuildTicketC(chipA, stepA, beatLine), "Ticket_C");
        AssetDatabase.SaveAssets();
    }

    // just C, into a scene already set up with A and B (leaves A, B and the options panel as they are)
    [MenuItem("Chop Hop/UI/4. Add Ticket UI C (Combo) to Scene")]
    public static void AddVariantC()
    {
        LoadShared();
        Image beatLine = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabDir}/BeatLine.prefab").GetComponent<Image>();
        Image chipA = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabDir}/IconChip_A.prefab").GetComponent<Image>();
        StepView stepA = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabDir}/Step_A.prefab").GetComponent<StepView>();
        SavePrefab(BuildTicketC(chipA, stepA, beatLine), "Ticket_C");
        AssetDatabase.SaveAssets();

        GameObject original = FindInactive(OriginalName);
        var variants = Object.FindFirstObjectByType<TicketRailVariants>(FindObjectsInactive.Include);
        if (original == null || variants == null)
        {
            Debug.LogError("TicketRailBuilder: run 'Build Everything' first (no original rail or TicketRailVariants in the scene).");
            return;
        }

        GameObject old = FindInactive(VariantCName);
        if (old) Undo.DestroyObjectImmediate(old);
        GameObject c = MakeVariantC(original);

        var so = new SerializedObject(variants);
        SerializedProperty list = so.FindProperty("variants");
        int index = -1;
        for (int i = 0; i < list.arraySize; i++)
            if (list.GetArrayElementAtIndex(i).FindPropertyRelative("name").stringValue == "C") index = i;
        if (index < 0) { index = list.arraySize; list.arraySize++; }
        SetVariant(list.GetArrayElementAtIndex(index), "C", "Combo", c);
        so.FindProperty("defaultVariant").intValue = index;
        so.ApplyModifiedPropertiesWithoutUndo();
        ShowOnly(variants, index);

        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        EditorSceneManager.SaveOpenScenes();
        Debug.Log("TicketRailBuilder: ticket UI C (Combo) added and made the default.");
    }

    // shows one variant in the scene and makes it the one the game starts with (the remembered choice too)
    static void ShowOnly(TicketRailVariants variants, int index)
    {
        SerializedProperty list = new SerializedObject(variants).FindProperty("variants");
        for (int i = 0; i < list.arraySize; i++)
        {
            var root = list.GetArrayElementAtIndex(i).FindPropertyRelative("root").objectReferenceValue as GameObject;
            if (root) root.SetActive(i == index);
        }
        PlayerPrefs.SetInt(TicketRailVariants.PrefKey, index);
        PlayerPrefs.Save();
        TMP_Text label = new SerializedObject(variants).FindProperty("label").objectReferenceValue as TMP_Text;
        if (label)
        {
            SerializedProperty v = list.GetArrayElementAtIndex(index);
            label.text = $"Ticket UI: {v.FindPropertyRelative("name").stringValue} ({v.FindPropertyRelative("description").stringValue})";
            EditorUtility.SetDirty(label);
        }
    }

    static GameObject MakeVariantC(GameObject original) =>
        // the active ticket is wider (card + lane), so the queue starts further out
        MakeVariant(original, VariantCName, "Ticket_C",
            active: new Vector2(0, -20), queue: new[] { 590f, 930f, 1270f }, spawn: 1610, score: -780, width: 3400);

    static GameObject SavePrefab(GameObject go, string name)
    {
        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(go, $"{PrefabDir}/{name}.prefab");
        Object.DestroyImmediate(go);
        return prefab;
    }

    static GameObject BuildChip(float size, float inset)
    {
        Image badge = Img("IconChip", null, circle, Color.white);
        badge.rectTransform.sizeDelta = new Vector2(size, size);
        Image glyph = Img("Glyph", badge.transform, null, Color.white);
        Stretch(glyph.rectTransform, inset);
        glyph.preserveAspect = true;
        return badge.gameObject;
    }

    // A: a wide row. Badge on the left, big label and hint, result on the right.
    static GameObject BuildStepA()
    {
        RectTransform root = Rect("Step_A", null);
        root.sizeDelta = new Vector2(390, 64);
        var view = root.gameObject.AddComponent<StepView>();

        RectTransform content = Rect("Content", root);
        Stretch(content, 0);

        Image badge = Img("Badge", content, circle, Color.white);
        Place(badge.rectTransform, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(36, 0), new Vector2(58, 58));
        Image icon = Img("Icon", badge.transform, null, Color.white);
        Stretch(icon.rectTransform, 9);

        TMP_Text label = Txt("Label", content, "Chop", 32, Ink, TextAlignmentOptions.Left, FontStyles.Bold);
        Place(label.rectTransform, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(74, 9), new Vector2(200, 36));
        TMP_Text hint = Txt("StationHint", content, "", 20, Muted, TextAlignmentOptions.Left, FontStyles.Italic);
        Place(hint.rectTransform, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(76, -18), new Vector2(210, 24));

        TMP_Text judgement = Txt("Judgement", content, "", 22, Color.white, TextAlignmentOptions.Right, FontStyles.Bold);
        Place(judgement.rectTransform, new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(-46, 0), new Vector2(130, 30));
        GameObject hit = Mark("HitMark", content, Good, check, new Vector2(1, 0.5f), new Vector2(-20, 0), 34);
        GameObject miss = Mark("MissMark", content, Bad, cross, new Vector2(1, 0.5f), new Vector2(-20, 0), 34);

        WireStep(view, badge, icon, label, hint, hit, miss, judgement, content);
        return root.gameObject;
    }

    // B: a tall chip for the horizontal track. Hint above, badge in the middle, label and result below.
    static GameObject BuildStepB()
    {
        RectTransform root = Rect("Step_B", null);
        root.sizeDelta = new Vector2(88, 210);
        var view = root.gameObject.AddComponent<StepView>();

        RectTransform content = Rect("Content", root);
        Stretch(content, 0);
        Vector2 mid = new(0.5f, 0.5f);

        TMP_Text hint = Txt("StationHint", content, "", 19, Muted, TextAlignmentOptions.Center, FontStyles.Italic);
        Place(hint.rectTransform, mid, mid, mid, new Vector2(0, 66), new Vector2(170, 24));
        Image badge = Img("Badge", content, circle, Color.white);
        Place(badge.rectTransform, mid, mid, mid, Vector2.zero, new Vector2(72, 72));
        Image icon = Img("Icon", badge.transform, null, Color.white);
        Stretch(icon.rectTransform, 11);
        TMP_Text label = Txt("Label", content, "Chop", 24, Ink, TextAlignmentOptions.Center, FontStyles.Bold);
        Place(label.rectTransform, mid, mid, mid, new Vector2(0, -54), new Vector2(170, 30));
        TMP_Text judgement = Txt("Judgement", content, "", 19, Color.white, TextAlignmentOptions.Center, FontStyles.Bold);
        Place(judgement.rectTransform, mid, mid, mid, new Vector2(0, -80), new Vector2(170, 24));
        GameObject hit = Mark("HitMark", content, Good, check, mid, new Vector2(28, 28), 30);
        GameObject miss = Mark("MissMark", content, Bad, cross, mid, new Vector2(28, 28), 30);

        WireStep(view, badge, icon, label, hint, hit, miss, judgement, content);
        return root.gameObject;
    }

    static GameObject Mark(string name, Transform parent, Color color, Sprite glyphSprite, Vector2 anchor, Vector2 pos, float size)
    {
        Image mark = Img(name, parent, circle, color);
        Place(mark.rectTransform, anchor, anchor, new Vector2(0.5f, 0.5f), pos, new Vector2(size, size));
        Image glyph = Img("Glyph", mark.transform, glyphSprite, Color.white);
        Stretch(glyph.rectTransform, size * 0.18f);
        mark.gameObject.SetActive(false);
        return mark.gameObject;
    }

    static void WireStep(StepView view, Image badge, Image icon, TMP_Text label, TMP_Text hint, GameObject hit, GameObject miss,
                         TMP_Text judgement, RectTransform content)
    {
        var so = new SerializedObject(view);
        so.FindProperty("badge").objectReferenceValue = badge;
        so.FindProperty("icon").objectReferenceValue = icon;
        so.FindProperty("label").objectReferenceValue = label;
        so.FindProperty("stationHint").objectReferenceValue = hint;
        so.FindProperty("hitMark").objectReferenceValue = hit;
        so.FindProperty("missMark").objectReferenceValue = miss;
        so.FindProperty("judgement").objectReferenceValue = judgement;
        so.FindProperty("swipeArrowOnly").boolValue = false; // swipes get a badge like the others
        so.FindProperty("swipeArrowScale").floatValue = 1f;
        so.FindProperty("emphasisRoot").objectReferenceValue = content;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    // shared by both tickets: paper, header with color strip + title + progress, compact body, stamp
    class TicketParts
    {
        public RectTransform root;
        public TicketView view;
        public TMP_Text title, progress, countdown, stampText;
        public Image strip, countdownBar;
        public RectTransform compactBody, iconRow;
        public GameObject stamp;
    }

    static TicketParts BuildTicketShell(string name, Vector2 compactSize, float headerHeight, float titleSize, float iconRowHeight)
    {
        var p = new TicketParts();
        Image paper = Img(name, null, rounded, Paper, sliced: true);
        paper.pixelsPerUnitMultiplier = 1.6f;
        p.root = paper.rectTransform;
        p.root.sizeDelta = compactSize;
        p.view = p.root.gameObject.AddComponent<TicketView>();

        RectTransform header = Rect("Header", p.root);
        Place(header, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), Vector2.zero, new Vector2(0, headerHeight));
        p.strip = Img("Strip", header, rounded, Color.white, sliced: true);
        p.strip.pixelsPerUnitMultiplier = 4f;
        Place(p.strip.rectTransform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, -8), new Vector2(-32, 12));
        p.title = Txt("Title", header, "#1 Burger", titleSize, Ink, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        p.title.rectTransform.anchorMin = Vector2.zero;
        p.title.rectTransform.anchorMax = Vector2.one;
        p.title.rectTransform.offsetMin = new Vector2(20, 0);
        p.title.rectTransform.offsetMax = new Vector2(-104, -16);
        p.title.enableAutoSizing = true;
        p.title.fontSizeMin = titleSize * 0.6f;
        p.title.fontSizeMax = titleSize;
        p.title.overflowMode = TextOverflowModes.Ellipsis;
        p.progress = Txt("Progress", header, "0 / 5", titleSize * 0.72f, Muted, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
        Place(p.progress.rectTransform, new Vector2(1, 0), new Vector2(1, 1), new Vector2(1, 0.5f), new Vector2(-18, -8), new Vector2(100, -16));
        Image divider = Img("Divider", header, null, new Color(0, 0, 0, 0.12f));
        Place(divider.rectTransform, new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 0), Vector2.zero, new Vector2(-24, 3));

        p.compactBody = Rect("CompactBody", p.root);
        Stretch(p.compactBody, 0);
        p.compactBody.offsetMax = new Vector2(0, -headerHeight);
        p.iconRow = Rect("IconRow", p.compactBody);
        Place(p.iconRow, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, -12), new Vector2(-24, iconRowHeight));
        var row = p.iconRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        row.spacing = 6;
        row.childAlignment = TextAnchor.MiddleCenter;
        row.childControlWidth = row.childControlHeight = false;
        row.childForceExpandWidth = row.childForceExpandHeight = false;
        p.countdown = Txt("Countdown", p.compactBody, "In 8 beats", titleSize * 0.8f, Ink, TextAlignmentOptions.Center, FontStyles.Bold);
        Place(p.countdown.rectTransform, new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 0), new Vector2(0, 30), new Vector2(-24, 44));
        Image barBg = Img("CountdownBarBg", p.compactBody, rounded, new Color(0, 0, 0, 0.1f), sliced: true);
        barBg.pixelsPerUnitMultiplier = 5f;
        Place(barBg.rectTransform, new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 0), new Vector2(0, 14), new Vector2(-40, 12));
        p.countdownBar = Img("CountdownBar", barBg.transform, null, new Color(0.95f, 0.55f, 0.15f));
        Stretch(p.countdownBar.rectTransform, 0);
        p.countdownBar.type = Image.Type.Filled;
        p.countdownBar.fillMethod = Image.FillMethod.Horizontal;
        p.countdownBar.fillOrigin = 0;

        // stamp sits on top of everything
        Image stamp = Img("Stamp", p.root, rounded, new Color(0.85f, 0.15f, 0.15f, 0.12f), sliced: true);
        stamp.pixelsPerUnitMultiplier = 1.5f;
        Place(stamp.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, -40), new Vector2(340, 120));
        var outline = stamp.gameObject.AddComponent<Outline>();
        outline.effectColor = new Color(0.75f, 0.12f, 0.12f, 0.9f);
        outline.effectDistance = new Vector2(4, -4);
        p.stampText = Txt("StampText", stamp.transform, "Perfect", 64, new Color(0.75f, 0.12f, 0.12f), TextAlignmentOptions.Center, FontStyles.Bold);
        Stretch(p.stampText.rectTransform, 0);
        stamp.gameObject.SetActive(false);
        p.stamp = stamp.gameObject;
        return p;
    }

    static GameObject BuildTicketA(Image chip, StepView step, Image beatLine)
    {
        const float header = 92;
        TicketParts p = BuildTicketShell("Ticket_A", new Vector2(340, 250), header, 40, 64);

        // lane: steps fall onto a thick hit line with a glowing "do it now" band
        RectTransform lane = Rect("LaneBody", p.root);
        Stretch(lane, 0);
        lane.offsetMin = new Vector2(0, 12);
        lane.offsetMax = new Vector2(0, -header);
        lane.gameObject.AddComponent<RectMask2D>();
        RectTransform beatLines = Rect("BeatLines", lane);
        Image hitLine = Img("HitLine", lane, null, Ink);
        hitLine.rectTransform.sizeDelta = new Vector2(0, 8);
        Image glow = Img("HitZone", hitLine.transform, rounded, Glow, sliced: true);
        glow.pixelsPerUnitMultiplier = 2f;
        Place(glow.rectTransform, new Vector2(0, 0.5f), new Vector2(1, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-12, 84));
        glow.transform.SetAsFirstSibling();
        RectTransform steps = Rect("Steps", lane);
        lane.gameObject.SetActive(false);
        p.stamp.transform.SetAsLastSibling();

        var so = new SerializedObject(p.view);
        WireShell(so, p, chip, lane, beatLines, steps, hitLine.rectTransform, beatLine, step);
        so.FindProperty("axis").enumValueIndex = (int)TicketView.LaneAxis.Vertical;
        so.FindProperty("hitLineY").floatValue = 110;
        so.FindProperty("unitsPerSecond").floatValue = 290;
        so.FindProperty("nextStepScale").floatValue = 1.2f;
        so.FindProperty("emphasisBeats").floatValue = 0.5f;
        so.FindProperty("holdTailWidth").floatValue = 44;
        so.FindProperty("compactSize").vector2Value = new Vector2(340, 250);
        so.FindProperty("activeSize").vector2Value = new Vector2(440, 700);
        so.ApplyModifiedPropertiesWithoutUndo();
        return p.root.gameObject;
    }

    static GameObject BuildTicketB(Image chip, StepView step, Image beatLine)
    {
        const float header = 84, pad = 14, cardWidth = 282;
        TicketParts p = BuildTicketShell("Ticket_B", new Vector2(320, 236), header, 38, 58);

        // Now card on the left: caption, a ring that fills as the step comes due, the action badge, label, hint
        NowCardParts card = BuildNowCard(p.root);
        RectTransform c = card.rect;
        c.anchorMin = new Vector2(0, 0);
        c.anchorMax = new Vector2(0, 1);
        c.pivot = new Vector2(0, 0.5f);
        c.offsetMin = new Vector2(pad, pad);
        c.offsetMax = new Vector2(pad + cardWidth, -header - 6);
        // track on the right: steps slide left into a hit ring next to the card
        Image track = Img("LaneBody", p.root, rounded, new Color(0, 0, 0, 0.05f), sliced: true);
        track.pixelsPerUnitMultiplier = 1.6f;
        RectTransform lane = track.rectTransform;
        Stretch(lane, 0);
        lane.offsetMin = new Vector2(pad * 2 + cardWidth, pad);
        lane.offsetMax = new Vector2(-pad, -header - 6);
        lane.gameObject.AddComponent<RectMask2D>();
        RectTransform beatLines = Rect("BeatLines", lane);
        Image hitLine = Img("HitLine", lane, null, new Color(Ink.r, Ink.g, Ink.b, 0.6f));
        hitLine.rectTransform.sizeDelta = new Vector2(6, 0);
        Image glow = Img("HitZone", hitLine.transform, rounded, Glow, sliced: true);
        glow.pixelsPerUnitMultiplier = 2f;
        Place(glow.rectTransform, new Vector2(0.5f, 0), new Vector2(0.5f, 1), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(112, -12));
        glow.transform.SetAsFirstSibling();
        Image hitRing = Img("HitRing", hitLine.transform, ring, Ink);
        Place(hitRing.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(96, 96));
        RectTransform steps = Rect("Steps", lane);
        lane.gameObject.SetActive(false);
        p.stamp.transform.SetAsLastSibling();

        var so = new SerializedObject(p.view);
        WireShell(so, p, chip, lane, beatLines, steps, hitLine.rectTransform, beatLine, step);
        WireNowCard(so, card);
        so.FindProperty("axis").enumValueIndex = (int)TicketView.LaneAxis.Horizontal;
        so.FindProperty("hitLineY").floatValue = 70;
        so.FindProperty("unitsPerSecond").floatValue = 320;
        so.FindProperty("nextStepScale").floatValue = 1.2f;
        so.FindProperty("emphasisBeats").floatValue = 0.5f;
        so.FindProperty("holdTailWidth").floatValue = 44;
        so.FindProperty("compactSize").vector2Value = new Vector2(320, 236);
        so.FindProperty("activeSize").vector2Value = new Vector2(920, 450);
        so.ApplyModifiedPropertiesWithoutUndo();
        return p.root.gameObject;
    }

    class NowCardParts
    {
        public RectTransform rect;
        public Image badge, glyph, ring;
        public TMP_Text caption, label, hint;
    }

    // the big "do this next" card (B and C): caption, a ring that fills as the step comes due, the action badge,
    // label and hint, laid out from its top. The caller places `rect`. Starts hidden (the ticket shows it when active).
    static NowCardParts BuildNowCard(Transform parent)
    {
        var parts = new NowCardParts();
        Image card = Img("NowCard", parent, rounded, new Color(0.93f, 0.90f, 0.83f), sliced: true);
        card.pixelsPerUnitMultiplier = 1.6f;
        RectTransform c = card.rectTransform;
        parts.rect = c;
        Vector2 top = new(0.5f, 1);
        parts.caption = Txt("Caption", c, "NEXT", 40, Ink, TextAlignmentOptions.Center, FontStyles.Bold);
        Place(parts.caption.rectTransform, new Vector2(0, 1), new Vector2(1, 1), top, new Vector2(0, -6), new Vector2(0, 46));
        RectTransform iconArea = Rect("Icon", c);
        Place(iconArea, top, top, top, new Vector2(0, -56), new Vector2(178, 178));
        Image ringBg = Img("RingBg", iconArea, ring, new Color(0, 0, 0, 0.1f));
        Stretch(ringBg.rectTransform, 0);
        Image ringFill = Img("Ring", iconArea, ring, Color.white);
        Stretch(ringFill.rectTransform, 0);
        ringFill.type = Image.Type.Filled;
        ringFill.fillMethod = Image.FillMethod.Radial360;
        ringFill.fillOrigin = (int)Image.Origin360.Top;
        ringFill.fillClockwise = true;
        Image nowBadge = Img("Badge", iconArea, circle, Color.white);
        Place(nowBadge.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(138, 138));
        Image nowGlyph = Img("Glyph", nowBadge.transform, null, Color.white);
        Stretch(nowGlyph.rectTransform, 22);
        TMP_Text nowLabel = Txt("Label", c, "CHOP", 40, Ink, TextAlignmentOptions.Center, FontStyles.Bold);
        Place(nowLabel.rectTransform, new Vector2(0, 1), new Vector2(1, 1), top, new Vector2(0, -238), new Vector2(0, 46));
        TMP_Text nowHint = Txt("Hint", c, "To plate", 26, Muted, TextAlignmentOptions.Center, FontStyles.Italic);
        Place(nowHint.rectTransform, new Vector2(0, 1), new Vector2(1, 1), top, new Vector2(0, -282), new Vector2(0, 32));
        parts.ring = ringFill;
        parts.badge = nowBadge;
        parts.glyph = nowGlyph;
        parts.label = nowLabel;
        parts.hint = nowHint;
        card.gameObject.SetActive(false);
        return parts;
    }

    static void WireNowCard(SerializedObject so, NowCardParts card)
    {
        so.FindProperty("nowCard").objectReferenceValue = card.rect.gameObject;
        so.FindProperty("nowBadge").objectReferenceValue = card.badge;
        so.FindProperty("nowGlyph").objectReferenceValue = card.glyph;
        so.FindProperty("nowLabel").objectReferenceValue = card.label;
        so.FindProperty("nowHint").objectReferenceValue = card.hint;
        so.FindProperty("nowRing").objectReferenceValue = card.ring;
        so.FindProperty("nowCaption").objectReferenceValue = card.caption;
        so.FindProperty("nowLeadBeats").floatValue = 2;
    }

    // C: A's vertical lane on the right, the Now card on the left with its badge level with the hit line, so
    // the eye goes from the step reaching the line straight across to the big "do this now" card
    static GameObject BuildTicketC(Image chip, StepView step, Image beatLine)
    {
        const float header = 92, pad = 14, cardWidth = 300, cardHeight = 340, laneWidth = 440, height = 760;
        const float laneBottom = 12, badgeFromCardTop = 56 + 178 / 2f; // see BuildNowCard
        TicketParts p = BuildTicketShell("Ticket_C", new Vector2(340, 250), header, 40, 64);

        NowCardParts card = BuildNowCard(p.root);
        RectTransform c = card.rect;
        c.anchorMin = c.anchorMax = new Vector2(0, 0);
        c.pivot = new Vector2(0, 0);
        c.anchoredPosition = new Vector2(pad, pad);
        c.sizeDelta = new Vector2(cardWidth, cardHeight);

        RectTransform lane = Rect("LaneBody", p.root);
        lane.anchorMin = new Vector2(0, 0);
        lane.anchorMax = new Vector2(1, 1);
        lane.pivot = new Vector2(0.5f, 0.5f);
        lane.offsetMin = new Vector2(pad * 2 + cardWidth, laneBottom);
        lane.offsetMax = new Vector2(-pad, -header);
        lane.gameObject.AddComponent<RectMask2D>();
        Image laneBg = Img("LaneBg", lane, rounded, new Color(0, 0, 0, 0.04f), sliced: true);
        laneBg.pixelsPerUnitMultiplier = 1.6f;
        Stretch(laneBg.rectTransform, 0);
        RectTransform beatLines = Rect("BeatLines", lane);
        Image hitLine = Img("HitLine", lane, null, Ink);
        hitLine.rectTransform.sizeDelta = new Vector2(0, 8);
        Image glow = Img("HitZone", hitLine.transform, rounded, Glow, sliced: true);
        glow.pixelsPerUnitMultiplier = 2f;
        Place(glow.rectTransform, new Vector2(0, 0.5f), new Vector2(1, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-12, 84));
        glow.transform.SetAsFirstSibling();
        RectTransform steps = Rect("Steps", lane);
        lane.gameObject.SetActive(false);
        p.stamp.transform.SetAsLastSibling();

        var so = new SerializedObject(p.view);
        WireShell(so, p, chip, lane, beatLines, steps, hitLine.rectTransform, beatLine, step);
        WireNowCard(so, card);
        so.FindProperty("axis").enumValueIndex = (int)TicketView.LaneAxis.Vertical;
        // the hit line sits level with the middle of the card's badge
        so.FindProperty("hitLineY").floatValue = pad + cardHeight - badgeFromCardTop - laneBottom;
        so.FindProperty("unitsPerSecond").floatValue = 290;
        so.FindProperty("nextStepScale").floatValue = 1.2f;
        so.FindProperty("emphasisBeats").floatValue = 0.5f;
        so.FindProperty("holdTailWidth").floatValue = 44;
        so.FindProperty("compactSize").vector2Value = new Vector2(340, 250);
        so.FindProperty("activeSize").vector2Value = new Vector2(pad * 3 + cardWidth + laneWidth, height);
        so.ApplyModifiedPropertiesWithoutUndo();
        return p.root.gameObject;
    }

    static void WireShell(SerializedObject so, TicketParts p, Image chip, RectTransform lane, RectTransform beatLines,
                          RectTransform steps, RectTransform hitLine, Image beatLine, StepView step)
    {
        so.FindProperty("title").objectReferenceValue = p.title;
        so.FindProperty("progress").objectReferenceValue = p.progress;
        so.FindProperty("headerStrip").objectReferenceValue = p.strip;
        so.FindProperty("compactBody").objectReferenceValue = p.compactBody.gameObject;
        so.FindProperty("iconRow").objectReferenceValue = p.iconRow;
        so.FindProperty("iconPrefab").objectReferenceValue = chip;
        so.FindProperty("countdown").objectReferenceValue = p.countdown;
        so.FindProperty("countdownBar").objectReferenceValue = p.countdownBar;
        so.FindProperty("laneBody").objectReferenceValue = lane.gameObject;
        so.FindProperty("lane").objectReferenceValue = lane;
        so.FindProperty("beatLineContainer").objectReferenceValue = beatLines;
        so.FindProperty("stepContainer").objectReferenceValue = steps;
        so.FindProperty("hitLine").objectReferenceValue = hitLine;
        so.FindProperty("beatLinePrefab").objectReferenceValue = beatLine;
        so.FindProperty("stepPrefab").objectReferenceValue = step;
        so.FindProperty("stamp").objectReferenceValue = p.stamp;
        so.FindProperty("stampText").objectReferenceValue = p.stampText;
        so.FindProperty("beatsPerMeasure").intValue = 4;
        so.FindProperty("beatLineThickness").floatValue = 2;
        so.FindProperty("measureLineThickness").floatValue = 5;
        so.FindProperty("beatLineColor").colorValue = new Color(0, 0, 0, 0.1f);
        so.FindProperty("measureLineColor").colorValue = new Color(0, 0, 0, 0.3f);
        so.FindProperty("followSharpness").floatValue = 10;
        so.FindProperty("stampPunchScale").floatValue = 1.6f;
    }

    // ---------------------------------------------------------------- scene

    [MenuItem("Chop Hop/UI/3. Set Up Scene (rails, toggle, swipe cue, options panel)")]
    public static void SetUpScene()
    {
        // the rail the scene started with is kept (switched off) as the template for both variants
        GameObject original = FindInactive(OriginalName);
        if (original == null)
        {
            TicketRailView rail = Object.FindFirstObjectByType<TicketRailView>(FindObjectsInactive.Include);
            if (rail == null) { Debug.LogError("TicketRailBuilder: no TicketRailView in the scene to start from."); return; }
            original = rail.gameObject;
            Undo.RecordObject(original, "Rename original rail");
            original.name = OriginalName;
        }
        original.SetActive(false);

        foreach (string name in new[] { VariantAName, VariantBName, VariantCName })
        {
            GameObject old = FindInactive(name);
            if (old) Undo.DestroyObjectImmediate(old);
        }

        GameObject a = MakeVariant(original, VariantAName, "Ticket_A",
            active: new Vector2(0, -20), queue: new[] { 400f, 740f, 1080f }, spawn: 1420, score: -600, width: 2800);
        GameObject b = MakeVariant(original, VariantBName, "Ticket_B",
            active: new Vector2(0, -20), queue: new[] { 650f, 985f }, spawn: 1400, score: -730, width: 3000);
        GameObject c = MakeVariantC(original);

        // the switch, and a button for it in the options panel
        GameObject switchGo = FindInactive("TicketRailVariants");
        if (switchGo == null)
        {
            switchGo = new GameObject("TicketRailVariants");
            Undo.RegisterCreatedObjectUndo(switchGo, "Create rail switch");
        }
        var variants = switchGo.GetComponent<TicketRailVariants>();
        if (variants == null) variants = switchGo.AddComponent<TicketRailVariants>();
        TMP_Text buttonLabel = AddOptionButton("Ticket UI", variants.Toggle);

        var so = new SerializedObject(variants);
        SerializedProperty list = so.FindProperty("variants");
        list.arraySize = 3;
        SetVariant(list.GetArrayElementAtIndex(0), "A", "Big Lane", a);
        SetVariant(list.GetArrayElementAtIndex(1), "B", "Now Card", b);
        SetVariant(list.GetArrayElementAtIndex(2), "C", "Combo", c);
        so.FindProperty("label").objectReferenceValue = buttonLabel;
        so.FindProperty("defaultVariant").intValue = DefaultVariant;
        so.ApplyModifiedPropertiesWithoutUndo();
        ShowOnly(variants, DefaultVariant);

        AddGameplayOptions();
        AddSwipeCue();
        MoveOptionsPanel();

        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        EditorSceneManager.SaveOpenScenes();
        Debug.Log("TicketRailBuilder: ticket rail A/B variants, toggle button, swipe cue and options panel set up.");
    }

    static GameObject MakeVariant(GameObject original, string name, string prefab, Vector2 active, float[] queue, float spawn, float score, float width)
    {
        GameObject go = Object.Instantiate(original, original.transform.parent);
        Undo.RegisterCreatedObjectUndo(go, "Create " + name);
        go.name = name;
        go.SetActive(true);
        Transform t = go.transform;
        t.position = new Vector3(original.transform.position.x, 1.25f, original.transform.position.z);
        var canvasRect = (RectTransform)t;
        canvasRect.sizeDelta = new Vector2(width, 900);

        var railBar = (RectTransform)t.Find("RailBar");
        if (railBar) railBar.sizeDelta = new Vector2(railBar.sizeDelta.x, 16);

        ((RectTransform)t.Find("ActiveSlot")).anchoredPosition = active;
        Transform queueRoot = t.Find("QueueSlots");
        while (queueRoot.childCount > queue.Length)
            Object.DestroyImmediate(queueRoot.GetChild(queueRoot.childCount - 1).gameObject);
        while (queueRoot.childCount < queue.Length)
            Object.Instantiate(queueRoot.GetChild(0), queueRoot);
        var slots = new RectTransform[queue.Length];
        for (int i = 0; i < queue.Length; i++)
        {
            var slot = (RectTransform)queueRoot.GetChild(i);
            slot.name = "Slot" + i;
            slot.anchoredPosition = new Vector2(queue[i], active.y);
            slots[i] = slot;
        }
        ((RectTransform)t.Find("SpawnSlot")).anchoredPosition = new Vector2(spawn, active.y);
        ((RectTransform)t.Find("PassSlot")).anchoredPosition = new Vector2(-450, -950);
        var scorePanel = (RectTransform)t.Find("ScorePanel");
        if (scorePanel)
        {
            scorePanel.anchoredPosition = new Vector2(score, active.y);
            scorePanel.localScale = Vector3.one * 1.25f;
        }

        var view = go.GetComponent<TicketRailView>();
        var so = new SerializedObject(view);
        so.FindProperty("ticketPrefab").objectReferenceValue =
            AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabDir}/{prefab}.prefab").GetComponent<TicketView>();
        SerializedProperty slotList = so.FindProperty("queueSlots");
        slotList.arraySize = slots.Length;
        for (int i = 0; i < slots.Length; i++) slotList.GetArrayElementAtIndex(i).objectReferenceValue = slots[i];
        so.ApplyModifiedPropertiesWithoutUndo();
        return go;
    }

    static void SetVariant(SerializedProperty p, string name, string description, GameObject root)
    {
        p.FindPropertyRelative("name").stringValue = name;
        p.FindPropertyRelative("description").stringValue = description;
        p.FindPropertyRelative("root").objectReferenceValue = root;
    }

    // grab mode + approach rate switches, each with its own options-panel button
    static void AddGameplayOptions()
    {
        GameObject go = FindInactive("GameplayOptions");
        if (go == null)
        {
            go = new GameObject("GameplayOptions");
            Undo.RegisterCreatedObjectUndo(go, "Create gameplay options");
        }
        var options = go.GetComponent<GameplayOptions>();
        if (options == null) options = go.AddComponent<GameplayOptions>();

        TMP_Text grabLabel = AddOptionButton("Grab", options.ToggleGrabMode);
        TMP_Text approachLabel = AddOptionButton("Approach", options.ToggleApproachRate);
        if (grabLabel) grabLabel.text = "Grab: Hold button";
        if (approachLabel) approachLabel.text = "Approach rate: Slow";

        var so = new SerializedObject(options);
        so.FindProperty("grabLabel").objectReferenceValue = grabLabel;
        so.FindProperty("approachLabel").objectReferenceValue = approachLabel;
        var interactors = Object.FindObjectsByType<UnityEngine.XR.Interaction.Toolkit.Interactors.NearFarInteractor>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        SerializedProperty list = so.FindProperty("interactors");
        list.arraySize = interactors.Length;
        for (int i = 0; i < interactors.Length; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = interactors[i];
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    // duplicates the options panel's "Play Again" button into a new button that calls `action`
    internal static TMP_Text AddOptionButton(string id, UnityEngine.Events.UnityAction action)
    {
        GameObject content = GameObject.Find("Spatial Panel Scroll/Scroll View/Viewport/Content");
        if (content == null) { Debug.LogWarning($"TicketRailBuilder: options panel not found; add a {id} button yourself."); return null; }

        // fit every button without scrolling
        var canvas = (RectTransform)content.GetComponentInParent<Canvas>().transform;
        bool isNew = content.transform.Find($"List Item Button ({id})") == null;
        int buttons = content.transform.childCount + (isNew ? 1 : 0);
        canvas.sizeDelta = new Vector2(canvas.sizeDelta.x, Mathf.Max(canvas.sizeDelta.y, 560, 160 + 67 * buttons));

        Transform existing = content.transform.Find($"List Item Button ({id})");
        Transform template = content.transform.Find("List Item Button");
        if (existing == null && template == null) return null;
        Transform item = existing;
        if (item == null)
        {
            item = Object.Instantiate(template, content.transform);
            Undo.RegisterCreatedObjectUndo(item.gameObject, $"Create {id} button");
            item.name = $"List Item Button ({id})";
        }
        item.SetAsLastSibling();

        Button button = item.GetComponentInChildren<Button>(true);
        for (int i = button.onClick.GetPersistentEventCount() - 1; i >= 0; i--)
            UnityEventTools.RemovePersistentListener(button.onClick, i);
        UnityEventTools.AddVoidPersistentListener(button.onClick, action);
        EditorUtility.SetDirty(button);
        return item.GetComponentInChildren<TMP_Text>(true);
    }

    static void AddSwipeCue()
    {
        var detector = Object.FindFirstObjectByType<BoardSwipeDetector>(FindObjectsInactive.Include);
        Transform board = null;
        if (detector) board = new SerializedObject(detector).FindProperty("board").objectReferenceValue as Transform;
        if (board == null)
        {
            GameObject b = GameObject.Find("CuttingBoard");
            if (b) board = b.transform;
        }
        if (board == null) { Debug.LogWarning("TicketRailBuilder: no cutting board found for the swipe cue."); return; }

        GameObject go = FindInactive("SwipeCue");
        if (go == null)
        {
            go = new GameObject("SwipeCue");
            Undo.RegisterCreatedObjectUndo(go, "Create swipe cue");
            go.transform.SetParent(board.parent, false);
        }
        var cue = go.GetComponent<SwipeCue>();
        if (cue == null) cue = go.AddComponent<SwipeCue>();
        var so = new SerializedObject(cue);
        so.FindProperty("conductor").objectReferenceValue = Object.FindFirstObjectByType<Conductor>(FindObjectsInactive.Include);
        so.FindProperty("board").objectReferenceValue = board;
        so.FindProperty("styles").objectReferenceValue = AssetDatabase.LoadAssetAtPath<ActionStyles>("Assets/Settings/ActionStyles.asset");
        so.FindProperty("chevronMaterial").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Material>($"{ArtDir}/BoardChevron.mat");
        so.FindProperty("arrowMaterial").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Material>($"{ArtDir}/BoardArrow.mat");
        // the tuned look: only shortly before the swipe, once the chopping is done, and not too loud
        so.FindProperty("leadBeats").floatValue = 1.5f;
        so.FindProperty("waitingIntensity").floatValue = 0f;
        so.FindProperty("maxIntensity").floatValue = 0.75f;
        so.FindProperty("chevronCount").intValue = 3;
        so.FindProperty("chevronLength").floatValue = 0.08f;
        so.FindProperty("chevronWidth").floatValue = 0.14f;
        so.FindProperty("arrowSize").floatValue = 0.13f;
        so.FindProperty("arrowHeight").floatValue = 0.07f;
        so.FindProperty("arrowBack").floatValue = 0.04f;
        so.FindProperty("arrowTravel").floatValue = 0.26f;
        so.FindProperty("arrowTilt").floatValue = 55f;
        so.FindProperty("labelSize").floatValue = 0.4f;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    // off to the player's right, past the plating counter, so it never covers the rail
    static void MoveOptionsPanel()
    {
        GameObject panel = GameObject.Find("UI/Spatial Panel Manipulator UI Examples");
        if (panel == null) return;
        Undo.RecordObject(panel.transform, "Move options panel");
        const float yaw = 105f, distance = 1.15f, scale = 0.16f;
        Vector3 dir = Quaternion.Euler(0, yaw, 0) * Vector3.forward;
        panel.transform.localScale = Vector3.one * scale;
        panel.transform.position = dir * distance + Vector3.up * 0.8f; // its canvas sits 2.5 units (scaled) above the root
        panel.transform.rotation = Quaternion.Euler(0, yaw, 0);
    }

    static GameObject FindInactive(string name)
    {
        foreach (GameObject root in EditorSceneManager.GetActiveScene().GetRootGameObjects())
        {
            if (root.name == name) return root;
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t.gameObject;
        }
        return null;
    }

    // ---------------------------------------------------------------- UI helpers

    static RectTransform Rect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        if (parent) rt.SetParent(parent, false);
        go.layer = LayerMask.NameToLayer("UI");
        return rt;
    }

    static Image Img(string name, Transform parent, Sprite sprite, Color color, bool sliced = false)
    {
        RectTransform rt = Rect(name, parent);
        var img = rt.gameObject.AddComponent<Image>();
        img.sprite = sprite;
        img.color = color;
        img.type = sliced ? Image.Type.Sliced : Image.Type.Simple;
        img.raycastTarget = false;
        return img;
    }

    static TextMeshProUGUI Txt(string name, Transform parent, string text, float size, Color color, TextAlignmentOptions align, FontStyles style)
    {
        RectTransform rt = Rect(name, parent);
        var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
        t.font = font;
        t.text = text;
        t.fontSize = size;
        t.color = color;
        t.alignment = align;
        t.fontStyle = style;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.raycastTarget = false;
        return t;
    }

    static void Place(RectTransform rt, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 pos, Vector2 size)
    {
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
        rt.pivot = pivot;
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
    }

    static void Stretch(RectTransform rt, float inset)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = new Vector2(inset, inset);
        rt.offsetMax = new Vector2(-inset, -inset);
    }
}
