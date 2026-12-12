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
    public static readonly Vector3 LeadMic = new Vector3(0, 1.96f, -6.32f);
    public static readonly Vector3 HarmonyMic = new Vector3(1.43f, 1.91f, -5.06f);
    public static readonly Vector3 BassStand = new Vector3(-1.76f, StageHeight, -5.78f);
    public static readonly Vector3 GuitarStand = new Vector3(3.26f, StageHeight, -5.98f);
    public static readonly Vector3 DrumKit = new Vector3(0, StageHeight, -3.58f);
    public static readonly Vector3 PianoBase = new Vector3(-3.68f, StageHeight, -4.32f);
    public const float PianoAngle = 57;

    public const float StandingEar = 1.63f, GalleryFloor = 4.21f;
    public const int SeatsPerSide = 8, GallerySeats = 19;
    public static float SeatX(int column) => 1.24f + column * .61f;
    public static float SeatYaw(int column) => -column * 1.8f;
    public static float GalleryX(int column) => 12.4f * ((column + .5f) / GallerySeats - .5f);

    // Keep the acoustic ear on a continuous slope between the 115 mm treads.
    public static float Floor(Vector3 p, bool balcony)
    {
        if (balcony) return GalleryFloor;
        float rake = Mathf.Clamp((FirstRow - p.z) / Pitch, 0, Rows - 1) * Rise;
        return rake + StageHeight * Mathf.SmoothStep(0, 1, (p.z - Lip + .57f) / .62f);
    }

    // Footprints include shoulder clearance. Separate axes allow sliding along an aisle.
    public static bool Walkable(Vector3 p, bool balcony)
    {
        float x = Mathf.Abs(p.x);
        if (balcony) return x <= 5.8f && p.z >= -22.35f && p.z <= -21.18f;
        if (x > 7.22f || p.z < Back + .65f || p.z > -2.6f) return false;
        if (p.z < FirstRow + .65f && p.z > FirstRow - (Rows - 1) * Pitch - .66f)
            return x <= .62f || x >= 6.18f;
        if (p.z < Lip - .55f) return true;
        if (x > 5.75f) return false;
        // Grand piano and bench, then the two chairs and music stands.
        bool Near(Vector3 center, float radius) =>
            (p.x-center.x)*(p.x-center.x) + (p.z-center.z)*(p.z-center.z) < radius*radius;
        if (Near(LeadMic + Vector3.left * .56f, .41f) || Near(HarmonyMic + Vector3.right * .56f, .41f) ||
            Near(BassStand, .54f) || Near(GuitarStand, .54f) ||
            (x < 1.21f && p.z > DrumKit.z - .99f)) return false;
        var piano = Quaternion.Euler(0, -PianoAngle, 0) * (p - PianoBase);
        if (Mathf.Abs(piano.x) < 1.09f && piano.z > -1.91f && piano.z < 1.52f) return false;
        if (p.x > 1.45f && p.x < 3.02f && p.z > -4.36f) return false;
        return !(p.x > 2.91f && p.x < 4.63f && p.z > -5.13f && p.z < -3.66f);
    }

    public static Vector3 Walk(Vector3 p, Vector3 delta, bool balcony)
    {
        int steps = Mathf.Max(1, Mathf.CeilToInt(delta.magnitude / .12f));
        delta /= steps;
        for (int i = 0; i < steps; i++)
        {
            Vector3 next = p + Vector3.right * delta.x;
            if (Walkable(next, balcony)) p = next;
            next = p + Vector3.forward * delta.z;
            if (Walkable(next, balcony)) p = next;
        }
        p.y = Floor(p, balcony) + StandingEar;
        return p;
    }
}
