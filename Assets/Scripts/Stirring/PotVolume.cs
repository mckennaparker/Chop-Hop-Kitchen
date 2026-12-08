using UnityEngine;

// The inside of a pot: a vertical cylinder in this transform's local space, from the floor up to the rim.
// StirDetector uses it to tell when the ladle tip is in the pot; LadlePotConstraint keeps the tip inside it.
// Put it on the pot's root and size it to the inner faces of the walls (the cyan gizmo).
public class PotVolume : MonoBehaviour
{
    [Tooltip("Inner radius of the walls (local units).")]
    [SerializeField, Min(0.01f)] float radius = 0.17f;
    [Tooltip("Height of the top of the pot's floor (local units).")]
    [SerializeField] float floorHeight = -0.1f;
    [Tooltip("Height of the rim (local units). Lifting the tip above this takes the ladle out of the pot.")]
    [SerializeField] float rimHeight = 0.18f;

    public float Radius => radius;
    public float FloorHeight => floorHeight;
    public float RimHeight => rimHeight;
    public Vector3 Up => transform.up;

    // inside the walls, above the floor and below the rim
    public bool Contains(Vector3 worldPoint)
    {
        Vector3 p = transform.InverseTransformPoint(worldPoint);
        return new Vector2(p.x, p.z).sqrMagnitude <= radius * radius
            && p.y >= floorHeight && p.y <= rimHeight;
    }

    public bool IsAboveRim(Vector3 worldPoint) => transform.InverseTransformPoint(worldPoint).y > rimHeight;

    // nearest point that is at least `margin` inside the walls and above the floor (the rim stays open)
    public Vector3 ClampInside(Vector3 worldPoint, float margin)
    {
        Vector3 p = transform.InverseTransformPoint(worldPoint);

        float maxRadius = Mathf.Max(0f, radius - margin);
        Vector2 radial = new(p.x, p.z);
        if (radial.sqrMagnitude > maxRadius * maxRadius)
        {
            radial = radial.normalized * maxRadius;
            p.x = radial.x;
            p.z = radial.y;
        }

        p.y = Mathf.Max(p.y, floorHeight + margin);
        return transform.TransformPoint(p);
    }

    // Like ClampInside, but eases in: points more than `margin + softness` inside the walls are untouched,
    // and from there the push grows smoothly so that nothing ever gets closer than `margin` to the wall.
    // No sudden stop when the tip reaches the wall, so the spoon slides along it instead of snapping.
    public Vector3 SoftClampInside(Vector3 worldPoint, float margin, float softness)
    {
        Vector3 p = transform.InverseTransformPoint(worldPoint);
        softness = Mathf.Max(1e-4f, softness);

        float limit = Mathf.Max(0f, radius - margin - softness); // past here the curve kicks in
        Vector2 radial = new(p.x, p.z);
        float r = radial.magnitude;
        if (r > limit && r > 1e-6f)
        {
            radial *= SoftLimit(r, limit, softness) / r;
            p.x = radial.x;
            p.z = radial.y;
        }

        float floor = floorHeight + margin + softness;
        if (p.y < floor) p.y = floor - SoftLimit(floor - p.y, 0f, softness);

        return transform.TransformPoint(p);
    }

    // identity up to `limit`, then bends over and never passes limit + softness
    static float SoftLimit(float x, float limit, float softness)
        => x <= limit ? x : limit + softness * Tanh((x - limit) / softness);

    static float Tanh(float x)
    {
        float e = Mathf.Exp(-2f * Mathf.Abs(x));
        return Mathf.Sign(x) * (1f - e) / (1f + e);
    }

    void OnValidate() => rimHeight = Mathf.Max(rimHeight, floorHeight + 0.01f);

    void OnDrawGizmos()
    {
        Gizmos.color = new Color(0f, 1f, 1f, 0.6f);
        Gizmos.matrix = transform.localToWorldMatrix;

        const int segments = 32;
        Vector3 prevTop = new(radius, rimHeight, 0f);
        Vector3 prevBottom = new(radius, floorHeight, 0f);
        for (int i = 1; i <= segments; i++)
        {
            float a = i * Mathf.PI * 2f / segments;
            Vector3 top = new(Mathf.Cos(a) * radius, rimHeight, Mathf.Sin(a) * radius);
            Vector3 bottom = new(top.x, floorHeight, top.z);

            Gizmos.DrawLine(prevTop, top);
            Gizmos.DrawLine(prevBottom, bottom);
            if (i % (segments / 4) == 0) Gizmos.DrawLine(top, bottom);

            prevTop = top;
            prevBottom = bottom;
        }

        Gizmos.matrix = Matrix4x4.identity;
    }
}
