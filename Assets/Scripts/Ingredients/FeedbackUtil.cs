using UnityEngine;

public static class FeedbackUtil
{
    // a child AudioSource set up for close-range game sounds (mostly 3D so it comes from the object)
    public static AudioSource CreateSource(Transform parent, string label, bool loop, float spatialBlend = 0.6f)
    {
        var go = new GameObject(label);
        go.transform.SetParent(parent, false);
        var source = go.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = loop;
        source.volume = loop ? 0f : 1f; // loops fade in; one-shots use their own volume scale
        source.spatialBlend = spatialBlend;
        source.minDistance = 0.5f;
        source.maxDistance = 6f;
        source.dopplerLevel = 0f;
        return source;
    }

    // fades a looping source toward a volume, starting / stopping it as needed
    public static void FadeLoop(AudioSource source, float target, float fadeSpeed)
    {
        if (source == null || source.clip == null) return;
        source.volume = Mathf.MoveTowards(source.volume, target, Time.deltaTime * fadeSpeed);
        if (source.volume > 0.001f && !source.isPlaying) source.Play();
        else if (source.volume <= 0.001f && target <= 0f && source.isPlaying) source.Stop();
    }

    // a vertex-colored streak (TrailRenderer) on a new child object, not emitting
    public static TrailRenderer CreateTrail(Transform parent, string label, Material material, float width, float time)
    {
        var go = new GameObject(label);
        go.transform.SetParent(parent, false);
        var trail = go.AddComponent<TrailRenderer>();
        trail.sharedMaterial = material;
        trail.time = time;
        trail.minVertexDistance = 0.008f;
        trail.widthMultiplier = width;
        trail.widthCurve = AnimationCurve.Linear(0f, 1f, 1f, 0.2f);
        trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        trail.receiveShadows = false;
        trail.emitting = false;
        return trail;
    }

    public static void SetTrailColor(TrailRenderer trail, Color color, float alpha)
    {
        trail.colorGradient = new Gradient
        {
            colorKeys = new[] { new GradientColorKey(color, 0f), new GradientColorKey(color, 1f) },
            alphaKeys = new[] { new GradientAlphaKey(alpha, 0f), new GradientAlphaKey(0f, 1f) },
        };
    }
}
