using System;
using UnityEngine;

// Holds only wet returns. The player owns direct playback, EQ, transport and mute/solo.
internal sealed class AureliaRenderer : IDisposable
{
    internal const int MaxSources = 12;
    private const int Surfaces = HallAcoustics.SurfaceCount;
    private readonly uint[] delays = new uint[HallAcoustics.MaxDelayMs + 1];
    private readonly uint late;
    private readonly GameObject listener;
    private readonly ulong[] outputs;
    private readonly LoadedSoundBank bank;
    private readonly HallSendBuffer sends;
    private readonly GameObject root;
    private readonly GameObject[] returns = new GameObject[MaxSources * Surfaces];
    private readonly Vector3[] sources = new Vector3[MaxSources];
    private readonly Vector3[] axes = new Vector3[MaxSources];
    private Vector3 previousEar;
    private float nextUpdate;

    internal AureliaRenderer(Camera camera, Transform parent)
    {
        listener = camera.gameObject;
        outputs = new[] { AkUnitySoundEngine.GetAkGameObjectID(listener) };
        bank = LoadedSoundBank.Load("AureliaAcoustics", out var result);
        if (bank == null) throw new InvalidOperationException("缺少 AureliaAcoustics 音库或加载失败 · " + result);
        try
        {
            for (int i = 1; i < delays.Length; i++)
                delays[i] = AkUnitySoundEngine.GetIDFromString("AureliaTap" + i);
            late = AkUnitySoundEngine.GetIDFromString("AureliaLate");
            sends = new HallSendBuffer(2 * Surfaces + 1);
            root = new GameObject("Aurelia • early returns");
            root.transform.SetParent(parent, false);
        }
        catch { Dispose(); throw; }
    }

    private GameObject Return(int slot, Vector3 position)
    {
        var node = returns[slot];
        if (!node)
        {
            node = new GameObject("Reflection " + slot);
            node.transform.SetParent(root.transform, false);
            node.transform.position = position;
            node.AddComponent<AkGameObj>().isEnvironmentAware = false;
            using (var mono = new AkChannelConfig(1, 4))
            {
                if (AkUnitySoundEngine.SetListeners(node, outputs, 1) != AKRESULT.AK_Success ||
                    AkUnitySoundEngine.SetListenerSpatialization(node, false, mono) != AKRESULT.AK_Success)
                {
                    UnityEngine.Object.Destroy(node);
                    throw new InvalidOperationException("反射点注册失败");
                }
            }
            returns[slot] = node;
        }
        node.transform.position = position;
        return node;
    }

    internal bool BeginUpdate(bool force, out bool moved)
    {
        moved = force;
        if (!force && Time.unscaledTime < nextUpdate) return false;
        nextUpdate = Time.unscaledTime + 1f / 30;
        var ear = listener.transform.position;
        moved |= (ear - previousEar).sqrMagnitude >= .0004f;
        if (moved) previousEar = ear;
        return true;
    }

    // Stem_Distance in the Wwise template applies the dry curve again between
    // emitter and auxiliary listener. Approximate its knots in dB so this leg
    // is not counted twice on top of the geometric path loss.
    private static float Attenuation(float meters)
    {
        if (meters <= 1) return 0;
        if (meters <= 2) return -3 * (meters - 1);
        if (meters <= 4) return -3 - 2.5f * (meters - 2);
        if (meters <= 8) return -8 - 2 * (meters - 4);
        if (meters <= 16) return -16 - 1.75f * (meters - 8);
        return -30 - 1.5f * (meters - 16);
    }

    internal void Route(int index, GameObject emitter, float wet, bool earlyOff, bool force,
        SourceProfile profile, Vector3 axis)
    {
        var source = emitter.transform.position;
        if (!force && (index >= MaxSources ||
            ((sources[index] - source).sqrMagnitude < .0004f && axes[index] == axis))) return;
        int count = 0;
        if (index < MaxSources) { sources[index] = source; axes[index] = axis; }
        if (wet > 0)
        {
            // The existing template ties game-defined wet attenuation to the dry curve.
            // Partially compensate for distance to keep the diffuse field audible at the back.
            float distance = Vector3.Distance(source, previousEar);
            float tail = wet * Mathf.Clamp(distance * .115f, .66f, 1.8f);
            sends.Set(count++, listener, late, tail);
            if (!earlyOff && index < MaxSources)
            {
                for (int wall = 0; wall < Surfaces; wall++)
                {
                    var path = HallAcoustics.Trace(source, previousEar, wall);
                    if (path.gain <= .0001f) continue;
                    var node = Return(index * Surfaces + wall, path.hit);
                    int low = Mathf.FloorToInt(path.milliseconds);
                    float blend = path.milliseconds - low;
                    Vector3 ray = path.hit - source;
                    float correction = Attenuation(distance / profile.range) - Attenuation(ray.magnitude / profile.range);
                    float trim = Mathf.Pow(10, Mathf.Clamp(correction, -24, 12) / 20);
                    float gain = Mathf.Min(.8f, wet * 3.2f * path.gain * profile.Radiation(axis, ray) * trim);
                    sends.Set(count++, node, delays[low], gain * (1 - blend));
                    if (blend > .0001f) sends.Set(count++, node, delays[low + 1], gain * blend);
                }
            }
        }
        var status = sends.Apply(emitter, count);
        if (status != AKRESULT.AK_Success) throw new InvalidOperationException(status.ToString());
    }

    public void Dispose()
    {
        if (root) UnityEngine.Object.Destroy(root);
        sends?.Dispose();
        bank?.Dispose();
    }
}
