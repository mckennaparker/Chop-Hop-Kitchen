using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Sets up the responsiveness changes in the open scene (re-runnable):
//   - chopping: no guide rings, ingredients glow white when a chop is due (Art/Chop/IngredientGlow.mat)
//   - swiping: any time after the chopping is done, a sweep of the knife low over the board toward the station
//   - height: TableHeightCalibrator on the GameplayOptions object, with a "Recalibrate height" options button
//   - position: PlayerPositionReset there too, with a "Reset position" options button
public static class ChoppingSetupBuilder
{
    const string GlowShader = "ChopHop/Glow Shell";
    const string GlowMaterialPath = "Assets/Art/Chop/IngredientGlow.mat";

    [MenuItem("Chop Hop/Gameplay/Set Up Chop Glow, Lenient Swipes and Height Calibration")]
    public static void SetUp()
    {
        Material glow = GlowMaterial();

        var station = Object.FindFirstObjectByType<CuttingStation>(FindObjectsInactive.Include);
        if (station != null)
        {
            var so = new SerializedObject(station);
            so.FindProperty("slicing.showGuideLines").boolValue = false;
            so.FindProperty("slicing.glowMaterial").objectReferenceValue = glow;
            // cut pieces come clearly apart
            so.FindProperty("slicing.separationSpeed").floatValue = 0.45f;
            so.FindProperty("slicing.cutPop").floatValue = 0.25f;
            so.FindProperty("slicing.sliceTip").floatValue = 7f;
            so.ApplyModifiedPropertiesWithoutUndo();
        }
        else Debug.LogWarning("ChoppingSetupBuilder: no CuttingStation in the scene.");

        var conductor = Object.FindFirstObjectByType<Conductor>(FindObjectsInactive.Include);
        if (conductor != null)
        {
            var so = new SerializedObject(conductor);
            so.FindProperty("swipeAnytime").boolValue = true;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        var detector = Object.FindFirstObjectByType<BoardSwipeDetector>(FindObjectsInactive.Include);
        if (detector != null)
        {
            var so = new SerializedObject(detector);
            // a sweep low over the board, either way, while a swipe is due
            so.FindProperty("anyDirection").boolValue = true;
            so.FindProperty("sweepHeight").floatValue = 0.25f;
            so.FindProperty("sweepMargin").floatValue = 0.15f;
            so.FindProperty("sweepDistance").floatValue = 0.08f;
            so.FindProperty("sideways").floatValue = 0.5f;
            so.FindProperty("turnBack").floatValue = 0.04f;
            so.FindProperty("stallSpeed").floatValue = 0.06f;
            so.FindProperty("stallTime").floatValue = 0.5f;
            so.FindProperty("exitGrace").floatValue = 0.1f;
            so.FindProperty("chopGuard").floatValue = 0.15f;
            so.FindProperty("contactHeight").floatValue = 0.04f;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        AddHeightCalibrator(station);

        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        EditorSceneManager.SaveOpenScenes();
        Debug.Log("ChoppingSetupBuilder: chop glow, lenient swipes and height calibration set up.");
    }

    static Material GlowMaterial()
    {
        var mat = AssetDatabase.LoadAssetAtPath<Material>(GlowMaterialPath);
        if (mat != null) return mat;
        Shader shader = Shader.Find(GlowShader);
        if (shader == null) { Debug.LogError($"ChoppingSetupBuilder: shader {GlowShader} not found."); return null; }
        mat = new Material(shader) { name = "IngredientGlow" };
        mat.SetColor("_Color", new Color(1f, 1f, 1f, 0.9f));
        mat.SetFloat("_Fill", 0.45f);
        mat.SetFloat("_RimPower", 2f);
        mat.SetFloat("_Extrude", 0.0015f);
        AssetDatabase.CreateAsset(mat, GlowMaterialPath);
        return mat;
    }

    static void AddHeightCalibrator(CuttingStation station)
    {
        GameObject go = GameObject.Find("GameplayOptions");
        if (go == null) go = new GameObject("GameplayOptions");
        var calibrator = go.GetComponent<TableHeightCalibrator>();
        if (calibrator == null) calibrator = go.AddComponent<TableHeightCalibrator>();

        Transform board = null;
        if (station != null) board = (new SerializedObject(station).FindProperty("cuttingBoard").objectReferenceValue as GameObject)?.transform;
        if (board == null) { var b = GameObject.Find("CuttingBoard"); if (b) board = b.transform; }

        TMP_Text label = TicketRailBuilder.AddOptionButton("Height", calibrator.Recalibrate);
        if (label) label.text = "Recalibrate height";

        var so = new SerializedObject(calibrator);
        so.FindProperty("origin").objectReferenceValue = Object.FindFirstObjectByType<Unity.XR.CoreUtils.XROrigin>(FindObjectsInactive.Include);
        so.FindProperty("tableSurface").objectReferenceValue = board;
        so.FindProperty("label").objectReferenceValue = label;
        so.ApplyModifiedPropertiesWithoutUndo();

        // and a button to put the player back at their spot, facing the counter
        var reset = go.GetComponent<PlayerPositionReset>();
        if (reset == null) reset = go.AddComponent<PlayerPositionReset>();
        var rso = new SerializedObject(reset);
        rso.FindProperty("origin").objectReferenceValue = so.FindProperty("origin").objectReferenceValue;
        rso.ApplyModifiedPropertiesWithoutUndo();
        TMP_Text resetLabel = TicketRailBuilder.AddOptionButton("Reset position", reset.ResetPosition);
        if (resetLabel) resetLabel.text = "Reset position";
    }
}
