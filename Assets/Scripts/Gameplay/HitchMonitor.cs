using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;

// Diagnostics for freezes: whenever a frame takes longer than Threshold, logs how long it took and where the
// main thread's time went (the game itself, the Unity editor around it, garbage collection, shader compiles,
// loading, waiting on the GPU / headset), plus the last few things the game logged before it.
// Starts itself when play begins; nothing to set up. Search the console / Editor.log for "[Hitch]".
public class HitchMonitor : MonoBehaviour
{
    const float Threshold = 0.08f; // seconds; a VR frame is ~0.011-0.014
    const int RecentLogs = 4;

    struct Marker { public string label; public ProfilerRecorder recorder; }

    readonly List<Marker> markers = new();
    readonly Queue<string> recent = new();
    int lastGcCount;
    float lastRealtime;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Create()
    {
        if (FindFirstObjectByType<HitchMonitor>() != null) return;
        var go = new GameObject("Hitch monitor");
        DontDestroyOnLoad(go);
        go.AddComponent<HitchMonitor>();
    }

    void OnEnable()
    {
        Add("game (PlayerLoop)", ProfilerCategory.Internal, "PlayerLoop");
        Add("editor (EditorLoop)", ProfilerCategory.Internal, "EditorLoop");
        Add("scripts Update", ProfilerCategory.Scripts, "BehaviourUpdate");
        Add("coroutines", ProfilerCategory.Scripts, "CoroutinesDelayedCalls");
        Add("garbage collection", ProfilerCategory.Memory, "GC.Collect");
        Add("shader compile", ProfilerCategory.Render, "Shader.CreateGPUProgram");
        Add("asset loading", ProfilerCategory.Loading, "Loading.ReadObject");
        Add("audio loading", ProfilerCategory.Audio, "AudioClip.LoadAudioData");
        Add("waiting on GPU/present", ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
        Add("XR wait frame", ProfilerCategory.Internal, "XR.WaitForGPU");
        Add("physics", ProfilerCategory.Physics, "FixedUpdate.PhysicsFixedUpdate");
        Add("rendering", ProfilerCategory.Render, "PostLateUpdate.FinishFrameRendering");
        Application.logMessageReceived += OnLog;
        lastGcCount = System.GC.CollectionCount(0);
        lastRealtime = Time.realtimeSinceStartup;
    }

    void OnDisable()
    {
        Application.logMessageReceived -= OnLog;
        foreach (Marker m in markers) m.recorder.Dispose();
        markers.Clear();
    }

    void Add(string label, ProfilerCategory category, string name)
    {
        var recorder = ProfilerRecorder.StartNew(category, name, 1);
        markers.Add(new Marker { label = label, recorder = recorder });
    }

    void OnLog(string message, string stack, LogType type)
    {
        if (message.StartsWith("[Hitch]")) return;
        int nl = message.IndexOf('\n');
        if (nl >= 0) message = message.Substring(0, nl);
        if (message.Length > 120) message = message.Substring(0, 120);
        recent.Enqueue($"{Time.realtimeSinceStartup:F2}s {message}");
        while (recent.Count > RecentLogs) recent.Dequeue();
    }

    void Update()
    {
        // the frame that just finished (markers report the previous frame's values, so they line up with it)
        float now = Time.realtimeSinceStartup;
        float frame = now - lastRealtime;
        lastRealtime = now;
        int gc = System.GC.CollectionCount(0);
        int collections = gc - lastGcCount;
        lastGcCount = gc;
        if (frame < Threshold || Time.frameCount < 30) return;

        var sb = new System.Text.StringBuilder();
        sb.Append($"[Hitch] frame took {frame * 1000f:F0}ms at {now:F2}s");
        if (collections > 0) sb.Append($", {collections} garbage collection(s)");
        sb.Append(" | ");
        foreach (Marker m in markers)
        {
            if (!m.recorder.Valid) continue;
            double ms = m.recorder.LastValue * 1e-6;
            if (ms >= 5.0) sb.Append($"{m.label}: {ms:F0}ms, ");
        }
        if (recent.Count > 0)
        {
            sb.Append("| just before: ");
            sb.Append(string.Join(" / ", recent));
        }
        Debug.LogWarning(sb.ToString());
    }
}
