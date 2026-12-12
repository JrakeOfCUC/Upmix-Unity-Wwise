using UnityEngine;

// The imported model's pivot is its acoustic origin. Local -Z faces the audience.
[DisallowMultipleComponent]
public sealed class StageSource : MonoBehaviour
{
    public string track;
}

internal readonly struct SourceProfile
{
    public readonly float range, rearGain, room;
    private SourceProfile(float range, float rearGain, float room)
    {
        this.range = range;
        this.rearGain = rearGain;
        this.room = room;
    }

    // Wwise distance scale, amplitude behind the source, default room send.
    public static SourceProfile For(string track)
    {
        switch (track)
        {
            case "Play_Stem_Vocal":   return new SourceProfile(1f, .42f, .12f);
            case "Play_Stem_Harmony": return new SourceProfile(.96f, .52f, .16f);
            case "Play_Stem_Bass":    return new SourceProfile(1.18f, .92f, .075f);
            case "Play_Stem_Drums":   return new SourceProfile(1.12f, .80f, .105f);
            case "Play_Stem_Guitar":  return new SourceProfile(.94f, .38f, .13f);
            case "Play_Stem_Piano":   return new SourceProfile(1.07f, .71f, .145f);
            case "Play_Stem_Other":   return new SourceProfile(1.03f, .75f, .15f);
            default:                  return new SourceProfile(1f, 1f, .12f);
        }
    }

    public float Radiation(Vector3 axis, Vector3 ray)
    {
        // No stage orientation in hand-placed and legacy layouts.
        if (axis == Vector3.zero || ray.sqrMagnitude < .0001f) return 1;
        return Mathf.Lerp(rearGain, 1, .5f + .5f * Vector3.Dot(axis, ray.normalized));
    }
}
