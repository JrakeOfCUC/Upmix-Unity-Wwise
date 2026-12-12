using UnityEngine;
using static ConcertHall;

// First-order specular paths. Geometry is independent of the visual LOD and Wwise.
internal static class HallAcoustics
{
    internal const int MaxDelayMs = 90;
    internal const int SurfaceCount = 7;
    internal const float SoundSpeed = 343f;

    internal struct Path
    {
        public Vector3 hit;
        public float milliseconds;
        public float gain;
    }

    private static bool UnderBalcony(Vector3 p) =>
        p.z <= -19.8f || (Mathf.Abs(p.x) >= 6.2f && p.z <= -6);

    private static bool CrossesBalcony(Vector3 a, Vector3 b)
    {
        const float deck = 4.02f;
        if ((a.y - deck) * (b.y - deck) >= 0) return false;
        return UnderBalcony(Vector3.Lerp(a, b, (deck - a.y) / (b.y - a.y)));
    }

    // Plane normals point into the room. Paths hitting the deck from below and
    // grazing a finite edge are rejected rather than extending the plane forever.
    internal static Path Trace(Vector3 source, Vector3 ear, int surface)
    {
        Vector3 normal;
        float offset, reflectivity;
        switch (surface)
        {
            case 0: normal = Vector3.right; offset = -HalfWidth; reflectivity = .76f; break;
            case 1: normal = Vector3.left; offset = -HalfWidth; reflectivity = .76f; break;
            case 2: normal = Vector3.back; offset = 0; reflectivity = .54f; break; // organ case
            case 3: normal = Vector3.forward; offset = Back; reflectivity = .42f; break;
            case 4: normal = Vector3.down; offset = -8.27f; reflectivity = .67f; break;
            case 5: normal = Vector3.up; offset = StageHeight; reflectivity = .58f; break;
            case 6: normal = Vector3.down; offset = -3.86f; reflectivity = .48f; break;
            default: return default;
        }

        float a = Vector3.Dot(source, normal) - offset;
        float b = Vector3.Dot(ear, normal) - offset;
        if (a <= .01f || b <= .01f) return default;
        Vector3 image = source - 2 * a * normal;
        Vector3 hit = Vector3.Lerp(ear, image, b / (a + b));
        if (Mathf.Abs(hit.x) > HalfWidth || hit.y < 0 || hit.y > 8.28f || hit.z < Back || hit.z > 0)
            return default;
        if (surface == 5 && (hit.z < Lip || Mathf.Abs(hit.x) > 6.4f)) return default;
        if (surface == 6 && !UnderBalcony(hit)) return default;
        if (CrossesBalcony(source, hit) || CrossesBalcony(hit, ear)) return default;

        float direct = Vector3.Distance(source, ear);
        float length = Vector3.Distance(image, ear);
        float ms = (length - direct) * (1000f / SoundSpeed);
        if (ms < 1 || ms >= MaxDelayMs) return default;
        // Fade near-coincident floor paths to avoid reinforcing the dry mix.
        float fade = Mathf.SmoothStep(0, 1, (ms - 1) / 5) *
            Mathf.SmoothStep(0, 1, (MaxDelayMs - ms) / 6);
        return new Path
        {
            hit = hit, milliseconds = ms,
            gain = reflectivity * fade * Mathf.Clamp01(Mathf.Max(1, direct) / length)
        };
    }
}
