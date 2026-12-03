using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// A little scripted helper: a pill-shaped body (its clothes and face are painted on, see PillMesh) with two
// floating gloves holding a serving tray over its head. It hops along points, turns, and catches things onto
// its tray (they hop over to it), so it never has to reach into a workstation. WaiterService drives it with the
// coroutines below. The root is at the feet, facing +Z.
//
// The body can be built in the editor (context menu: Build body), which fills in the references below.
public class Waiter : MonoBehaviour
{
    [Header("Rig")]
    [Tooltip("The pill (pivot at its bottom); squashes and waddles while hopping.")]
    [SerializeField] Transform body;
    [Tooltip("Top surface of the tray: whatever it carries sits here.")]
    [SerializeField] Transform tray;
    [SerializeField] Transform leftHand, rightHand;

    [Header("Size")]
    [SerializeField, Min(0.2f)] float height = 1f;
    [SerializeField, Min(0.05f)] float radius = 0.18f;
    [Tooltip("Tray height above the feet.")]
    [SerializeField, Min(0.2f)] float trayHeight = 1.1f;
    [SerializeField, Min(0.05f)] float trayRadius = 0.16f;

    [Header("Walking")]
    [SerializeField, Min(0.1f)] float walkSpeed = 1.8f;
    [SerializeField, Min(10f)] float turnSpeed = 540f;
    [Tooltip("Meters per hop.")]
    [SerializeField, Min(0.05f)] float hopLength = 0.32f;
    [SerializeField, Min(0f)] float hopHeight = 0.045f;
    [Tooltip("Side-to-side rock while hopping (degrees).")]
    [SerializeField, Range(0f, 20f)] float waddle = 7f;
    [Tooltip("How much the body squashes when it lands each hop.")]
    [SerializeField, Range(0f, 0.3f)] float squash = 0.08f;

    [Header("Materials (used when building the body)")]
    [SerializeField] Material bodyMaterial;
    [SerializeField] Material gloveMaterial;
    [SerializeField] Material trayMaterial;

    float walkPhase, idleTime, landBounce;
    bool walking;
    Vector3 trayRest, leftRest, rightRest;

    public Transform Tray => tray;

    void Awake()
    {
        if (body == null) BuildBody();
        trayRest = tray.localPosition;
        leftRest = leftHand.localPosition;
        rightRest = rightHand.localPosition;
    }

    // ---------- Actions (coroutines) ----------

    public IEnumerator Walk(IList<Vector3> points)
    {
        walking = true;
        foreach (Vector3 target in points)
        {
            Vector3 goal = new(target.x, transform.position.y, target.z);
            while ((goal - transform.position).sqrMagnitude > 0.0004f)
            {
                Vector3 to = goal - transform.position;
                Quaternion look = Quaternion.LookRotation(to.normalized, Vector3.up);
                transform.rotation = Quaternion.RotateTowards(transform.rotation, look, turnSpeed * Time.deltaTime);

                float step = Mathf.Min(walkSpeed * Time.deltaTime, to.magnitude);
                transform.position += to.normalized * step;
                walkPhase += step / hopLength * Mathf.PI;
                yield return null;
            }
        }
        walking = false;
        walkPhase = 0f;
    }

    public IEnumerator Face(Vector3 point)
    {
        Vector3 to = point - transform.position;
        to.y = 0f;
        if (to.sqrMagnitude < 1e-6f) yield break;
        Quaternion look = Quaternion.LookRotation(to.normalized, Vector3.up);
        while (Quaternion.Angle(transform.rotation, look) > 0.5f)
        {
            transform.rotation = Quaternion.RotateTowards(transform.rotation, look, turnSpeed * Time.deltaTime);
            yield return null;
        }
        transform.rotation = look;
    }

    // puts an item straight onto the tray (its origin = its bottom)
    public void PlaceOnTray(Transform item)
    {
        if (item == null) return;
        item.SetParent(tray, false);
        item.localPosition = Vector3.zero;
        item.localRotation = Quaternion.identity;
    }

    // the item hops from where it is onto the tray along an arc; the tray dips a little as it lands
    public IEnumerator Catch(Transform item, float duration, float arcHeight)
    {
        if (item == null) yield break;
        item.SetParent(null, true);
        Vector3 from = item.position;
        Quaternion fromRotation = item.rotation;
        for (float t = 0f; t < duration && item != null; t += Time.deltaTime)
        {
            float k = t / duration;
            Vector3 to = tray.position; // the tray may be bobbing: aim at where it is now
            item.position = Vector3.Lerp(from, to, k) + Vector3.up * (arcHeight * 4f * k * (1f - k));
            item.rotation = Quaternion.Slerp(fromRotation, tray.rotation, k);
            yield return null;
        }
        if (item == null) yield break;
        PlaceOnTray(item);
        Bump();
    }

    // a little dip of the tray and hands, e.g. when something lands on it
    public void Bump() => landBounce = 1f;

    // ---------- Animation ----------

    void LateUpdate()
    {
        idleTime += Time.deltaTime;
        landBounce = Mathf.MoveTowards(landBounce, 0f, Time.deltaTime * 5f);

        // hopping: up and down with a squash on each landing, rocking side to side
        float hop = walking ? Mathf.Abs(Mathf.Sin(walkPhase)) : 0f;
        float land = walking ? 1f - hop : 0f;
        float rock = walking ? Mathf.Sin(walkPhase) * waddle : 0f;
        float breathe = walking ? 0f : Mathf.Sin(idleTime * 3f) * 0.012f;
        float squashY = 1f - squash * land * land + breathe;
        float stretchXZ = 1f / Mathf.Sqrt(Mathf.Max(0.5f, squashY));

        body.localPosition = new Vector3(0f, hop * hopHeight, 0f);
        body.localRotation = Quaternion.Euler(0f, 0f, rock);
        body.localScale = new Vector3(stretchXZ, squashY, stretchXZ);

        // the tray and gloves follow the hop a beat late and dip when something lands
        float lift = hop * hopHeight * 0.8f - landBounce * 0.03f + breathe * height * 0.5f;
        Vector3 sway = new(rock * 0.002f, lift, 0f);
        tray.localPosition = trayRest + sway;
        tray.localRotation = Quaternion.Euler(0f, 0f, rock * 0.3f);
        leftHand.localPosition = leftRest + sway;
        rightHand.localPosition = rightRest + sway;
    }

    // ---------- Body ----------

    [ContextMenu("Build body")]
    public void BuildBody()
    {
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            if (Application.isPlaying) Destroy(transform.GetChild(i).gameObject);
            else DestroyImmediate(transform.GetChild(i).gameObject);
        }

        // the pill, clothes and face painted on
        var pill = new GameObject("Body");
        pill.transform.SetParent(transform, false);
        pill.AddComponent<MeshFilter>();
        var r = pill.AddComponent<MeshRenderer>();
        if (bodyMaterial != null) r.sharedMaterial = bodyMaterial;
        var pm = pill.AddComponent<PillMesh>();
        SetPill(pm, height, radius);
        body = pill.transform;

        // tray overhead, held up by two floating gloves
        tray = new GameObject("Tray").transform;
        tray.SetParent(transform, false);
        tray.localPosition = new Vector3(0f, trayHeight, 0.03f);
        var plate = Part(PrimitiveType.Cylinder, "Tray disc", tray, new Vector3(0f, -0.005f, 0f), new Vector3(trayRadius * 2f, 0.005f, trayRadius * 2f), trayMaterial);
        plate.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;

        float handY = trayHeight - 0.05f;
        leftHand = Part(PrimitiveType.Sphere, "Left glove", transform, new Vector3(-trayRadius * 0.85f, handY, 0.03f), new Vector3(0.075f, 0.06f, 0.075f), gloveMaterial).transform;
        rightHand = Part(PrimitiveType.Sphere, "Right glove", transform, new Vector3(trayRadius * 0.85f, handY, 0.03f), new Vector3(0.075f, 0.06f, 0.075f), gloveMaterial).transform;
    }

    static void SetPill(PillMesh pm, float height, float radius)
    {
        // PillMesh keeps its size in private serialized fields; set them the same way the inspector would
#if UNITY_EDITOR
        var so = new UnityEditor.SerializedObject(pm);
        so.FindProperty("height").floatValue = height;
        so.FindProperty("radius").floatValue = radius;
        so.ApplyModifiedPropertiesWithoutUndo();
#endif
        pm.Build();
    }

    static GameObject Part(PrimitiveType type, string name, Transform parent, Vector3 localPosition, Vector3 scale, Material material)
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
