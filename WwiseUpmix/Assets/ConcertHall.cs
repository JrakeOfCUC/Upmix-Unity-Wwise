using UnityEngine;

// Dimensions are shared by the imported model and the listening camera (metres).
public sealed class ConcertHall : MonoBehaviour
{
    public const float HalfWidth = 8f, Back = -23f, Front = 1f;
    public const float StageHeight = .4f, Lip = -7.6f;
    public const int Rows = 11;
    public const float FirstRow = -10.8f, Pitch = 1.04f, Rise = .115f;

    public static readonly Vector3 FrontSeat = new Vector3(0, 1, -10);
    public static readonly Vector3 Balcony = new Vector3(0, 5.62f, -20.38f);

    // Playback can pass through seat rows for A/B listening. Keep the ear above the
    // raked floor and inside the room. The spatial editor retains its free camera.
    public static Vector3 ListeningPosition(Vector3 p, bool balcony)
    {
        if (balcony)
            return new Vector3(Mathf.Clamp(p.x, -5.9f, 5.9f), Balcony.y, Mathf.Clamp(p.z, Back + .5f, -20.1f));
        p.x = Mathf.Clamp(p.x, -HalfWidth + .65f, HalfWidth - .65f);
        p.z = Mathf.Clamp(p.z, Back + .7f, -2.5f);
        float rake = Mathf.Clamp((FirstRow - p.z) / Pitch, 0, Rows - 1) * Rise;
        // Blend from the seated reference to standing ear height on the platform.
        float stage = Mathf.SmoothStep(0, StageHeight + .65f, (p.z - Lip + 1.5f) / 1.5f)
            * Mathf.SmoothStep(0, 1, (6.9f - Mathf.Abs(p.x)) / .7f);
        p.y = 1f + stage + rake;
        return p;
    }
}
