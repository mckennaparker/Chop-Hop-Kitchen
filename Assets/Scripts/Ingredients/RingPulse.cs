using System.Collections.Generic;
using UnityEngine;

// Expanding, fading ring flat on a surface: splashes and impact marks. Pooled.
public class RingPulse : MonoBehaviour
{
    static readonly Stack<RingPulse> pool = new();
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");

    Renderer rend;
    MaterialPropertyBlock block;
    Color color;
    float start, duration, size;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => pool.Clear();

    public static void Spawn(Material material, Vector3 position, Vector3 normal, Color color, float size, float duration)
    {
        RingPulse ring = null;
        while (pool.Count > 0 && ring == null) ring = pool.Pop(); // skip any destroyed with their scene
        if (ring == null)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = "RingPulse";
            Object.Destroy(go.GetComponent<Collider>());
            ring = go.AddComponent<RingPulse>();
            ring.rend = go.GetComponent<Renderer>();
            ring.rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ring.rend.receiveShadows = false;
            ring.block = new MaterialPropertyBlock();
        }

        ring.rend.sharedMaterial = material;
        // a quad faces -Z; point its front along the normal, lifted a hair to avoid z-fighting
        ring.transform.SetPositionAndRotation(position + normal * 0.002f, Quaternion.LookRotation(-normal));
        ring.color = color;
        ring.size = size;
        ring.duration = Mathf.Max(0.01f, duration);
        ring.start = Time.time;
        ring.gameObject.SetActive(true);
        ring.Apply(0f);
    }

    void Update()
    {
        float t = (Time.time - start) / duration;
        if (t >= 1f)
        {
            gameObject.SetActive(false);
            pool.Push(this);
            return;
        }
        Apply(t);
    }

    void Apply(float t)
    {
        float eased = 1f - (1f - t) * (1f - t);
        transform.localScale = Vector3.one * Mathf.Lerp(size * 0.35f, size, eased);
        Color c = color;
        c.a *= 1f - t;
        block.SetColor(BaseColorId, c);
        block.SetColor(ColorId, c);
        rend.SetPropertyBlock(block);
    }
}
