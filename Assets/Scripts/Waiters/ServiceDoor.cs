using UnityEngine;

// The kitchen door the waiters come out of. Put it on the room side of a wall, at floor level, with its
// forward (+Z) pointing into the room. Builds a frame, a dark doorway and a door that swings open whenever a
// waiter comes through (Open), then closes again on its own. Waiters appear just behind it, inside the wall,
// so they step out of the dark doorway.
public class ServiceDoor : MonoBehaviour
{
    [SerializeField, Min(0.2f)] float width = 0.7f;
    [SerializeField, Min(0.3f)] float height = 1.3f;
    [SerializeField, Min(0f)] float openAngle = 100f;
    [SerializeField, Min(0.05f)] float swingTime = 0.25f;
    [Tooltip("Seconds the door stays open after the last waiter came through.")]
    [SerializeField, Min(0f)] float stayOpen = 0.9f;
    [Tooltip("How far behind the door (inside the wall) waiters appear, in meters.")]
    [SerializeField, Min(0f)] float spawnDepth = 0.35f;

    [Header("Look (used when building)")]
    [SerializeField] Material frameMaterial;
    [SerializeField] Material doorMaterial;
    [SerializeField] Material darkMaterial;

    [Header("Sound")]
    [SerializeField] AudioClip openClip;
    [SerializeField, Range(0f, 1f)] float openVolume = 0.5f;

    [SerializeField, HideInInspector] Transform hinge;

    float openness, closeAt;
    bool open;
    AudioSource source;

    public Vector3 SpawnPoint => transform.position - transform.forward * spawnDepth;
    public Vector3 Doorstep => transform.position + transform.forward * 0.3f;

    void Awake()
    {
        if (hinge == null) Build();
        source = FeedbackUtil.CreateSource(transform, "Door sounds", false);
    }

    public void Open()
    {
        closeAt = Time.time + Mathf.Max(stayOpen, swingTime);
        if (open) return;
        open = true;
        if (openClip != null) source.PlayOneShot(openClip, openVolume);
    }

    void Update()
    {
        if (open && Time.time >= closeAt) open = false;
        openness = Mathf.MoveTowards(openness, open ? 1f : 0f, Time.deltaTime / swingTime);
        float eased = openness * openness * (3f - 2f * openness);
        if (hinge != null) hinge.localRotation = Quaternion.Euler(0f, -openAngle * eased, 0f); // swings into the room
    }

    [ContextMenu("Build door")]
    public void Build()
    {
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            if (Application.isPlaying) Destroy(transform.GetChild(i).gameObject);
            else DestroyImmediate(transform.GetChild(i).gameObject);
        }

        const float frame = 0.06f, depth = 0.04f;
        Part("Doorway", transform, new Vector3(0f, height * 0.5f, 0.003f), new Vector3(width, height, 0.002f), darkMaterial);
        Part("Frame left", transform, new Vector3(-(width + frame) * 0.5f, (height + frame) * 0.5f, depth * 0.5f), new Vector3(frame, height + frame, depth), frameMaterial);
        Part("Frame right", transform, new Vector3((width + frame) * 0.5f, (height + frame) * 0.5f, depth * 0.5f), new Vector3(frame, height + frame, depth), frameMaterial);
        Part("Frame top", transform, new Vector3(0f, height + frame * 0.5f, depth * 0.5f), new Vector3(width + frame * 2f, frame, depth), frameMaterial);

        hinge = new GameObject("Hinge").transform;
        hinge.SetParent(transform, false);
        hinge.localPosition = new Vector3(-width * 0.5f, 0f, 0.02f);
        Part("Door", hinge, new Vector3(width * 0.5f, height * 0.5f, 0f), new Vector3(width - 0.01f, height - 0.01f, 0.03f), doorMaterial);
        Part("Window", hinge, new Vector3(width * 0.5f, height * 0.68f, 0.017f), new Vector3(width * 0.32f, width * 0.32f, 0.004f), darkMaterial)
            .transform.localRotation = Quaternion.Euler(0f, 0f, 45f);
        Part("Knob", hinge, new Vector3(width * 0.85f, height * 0.48f, 0.03f), new Vector3(0.045f, 0.045f, 0.045f), frameMaterial, PrimitiveType.Sphere);
    }

    static GameObject Part(string name, Transform parent, Vector3 localPosition, Vector3 scale, Material material, PrimitiveType type = PrimitiveType.Cube)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        var collider = go.GetComponent<Collider>();
        if (Application.isPlaying) Destroy(collider); else DestroyImmediate(collider);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;
        go.transform.localScale = scale;
        if (material != null) go.GetComponent<Renderer>().sharedMaterial = material;
        return go;
    }
}
