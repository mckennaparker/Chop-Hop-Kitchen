using UnityEngine;

// Shape info for one half of a cut ingredient (added by Cuttable when it splits), so whatever receives it
// can lay it down sensibly: flat side down on a tray, rounded side poking out of the surface in soup.
public class CutPiece : MonoBehaviour
{
    [Tooltip("Local direction the rounded side bulges toward (away from the flat cut face).")]
    public Vector3 localBulge = Vector3.up;
    [Tooltip("Where the flat face is, along localBulge from the pivot (local units).")]
    public float localFlatOffset;
    [Tooltip("Radius of the whole ingredient it came from (local units).")]
    public float localRadius = 0.5f;

    // the order this piece was cut for, set when it's swiped off the board; waiters serve an order's pieces
    [System.NonSerialized] public Ticket ticket;

    float Scale => transform.lossyScale.x;
    public float Radius => localRadius * Scale;

    // Turns the piece so its rounded side points along `bulgeDirection` (world), with a random spin about it,
    // and moves it so the middle of the flat face sits at `facePoint`.
    public void Rest(Vector3 facePoint, Vector3 bulgeDirection)
    {
        Vector3 bulge = transform.TransformDirection(localBulge).normalized;
        Quaternion rotation = Quaternion.AngleAxis(Random.Range(0f, 360f), bulgeDirection)
                            * Quaternion.FromToRotation(bulge, bulgeDirection) * transform.rotation;
        transform.rotation = rotation;
        transform.position = facePoint - bulgeDirection.normalized * (localFlatOffset * Scale);
    }

    // id of the order a piece belongs to (0 = none)
    public static int TicketIdOf(Transform piece) =>
        piece.TryGetComponent(out CutPiece cut) && cut.ticket != null ? cut.ticket.id : 0;

    public static float RadiusOf(Transform piece) =>
        piece.TryGetComponent(out CutPiece cut) ? cut.Radius : 0.5f * piece.lossyScale.x;

    // floats a piece in liquid: rounded side up, flat face `submerged` x its radius below the surface,
    // so a dome pokes out like a chunk in soup
    public static void Float(Transform piece, Vector3 surfacePoint, Vector3 up, float submerged = 0.35f)
    {
        Rest(piece, surfacePoint - up.normalized * (RadiusOf(piece) * submerged), up);
    }

    // a piece without CutPiece info is treated as a sphere resting on its bottom
    public static void Rest(Transform piece, Vector3 facePoint, Vector3 bulgeDirection)
    {
        if (piece.TryGetComponent(out CutPiece cut))
        {
            cut.Rest(facePoint, bulgeDirection);
            return;
        }
        float radius = 0.5f * piece.lossyScale.x;
        piece.position = facePoint + bulgeDirection.normalized * radius; // its "face" is the bottom point
    }
}
