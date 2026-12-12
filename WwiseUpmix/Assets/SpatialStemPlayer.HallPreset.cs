using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

public sealed partial class SpatialStemPlayer
{
    private bool hallPreset;
    private LoadedSoundBank hallBank;
    private float initialMinimapRadius;
    private GameObject[] hallReturns;
    private HallSendBuffer hallSends;

    private SpatialLayout MakeHallLayout(string songId)
    {
        SongRecord info = songLibrary != null ? songLibrary.FindById(songId) : null;
        var entries = new List<SpatialLayout.Entry>(HallStage.Length);
        for (int i = 0; i < HallStage.Length; i++)
        {
            string role = SongRecord.RoleFromEvent(HallStage[i].Track);
            if (info != null && !info.HasRole(role)) continue;
            bool muted = HallStage[i].Muted;
            if (string.Equals(role, "Instrumental", StringComparison.OrdinalIgnoreCase) &&
                info != null && !info.muteInstrumentalByDefault &&
                info.roles != null && info.roles.Length <= 2)
                muted = false;
            entries.Add(new SpatialLayout.Entry
            {
                track = HallStage[i].Track,
                sourceSong = songId,
                position = HallStage[i].Position,
                muted = muted
            });
        }
        return new SpatialLayout
        {
            version = 2, song = songId, objects = entries.ToArray(), hallPreset = true,
            reflectionProfile = DynamicHall ? 1 : 0, bypassReflections = DynamicHall && bypassReflections
        };
    }

    private bool PrepareHall()
    {
        if (hallReturns != null) return true;
        if (Camera.main == null) { switchError = "未找到主摄像机。"; return false; }
        hallBank = LoadedSoundBank.Load(HallBankName, out var result);
        if (hallBank == null)
        {
            switchError = "音乐厅预设音库未就绪，请重新生成 SoundBank：" + result;
            return false;
        }
        hallReturns = new GameObject[HallReturns.Length];
        try
        {
            hallSends = new HallSendBuffer(hallReturns.Length);
            var listenerIds = new[] { AkUnitySoundEngine.GetAkGameObjectID(Camera.main.gameObject) };
            using (var mono = new AkChannelConfig(1, 4)) // AK_SPEAKER_FRONT_CENTER
            for (int i = 0; i < hallReturns.Length; i++)
            {
                var node = hallReturns[i] = new GameObject(HallReturns[i].Name);
                node.transform.position = HallReturns[i].Position;
                node.transform.SetParent(transform, true);
                node.AddComponent<AkGameObj>().isEnvironmentAware = false;
                CheckHallResult(AkUnitySoundEngine.SetListeners(node, listenerIds, 1));
                // Receive a mono feed without input-direction panning; the AuxBus positions its output.
                CheckHallResult(AkUnitySoundEngine.SetListenerSpatialization(node, false, mono));
            }
            return true;
        }
        catch (Exception ex)
        {
            switchError = "无法初始化音乐厅空间返回：" + ex.Message;
            DisposeHall();
            return false;
        }
    }

    private static void CheckHallResult(AKRESULT result)
    {
        if (result != AKRESULT.AK_Success) throw new InvalidOperationException(result.ToString());
    }

    private void SetHallActive(bool active)
    {
        hallPreset = active;
        minimapRadius = active ? Mathf.Max(8, initialMinimapRadius) : initialMinimapRadius;
        // Keep game objects registered while old effect tails finish. No new sends when inactive.
    }

    private AKRESULT SetHallSends(GameObject emitter, float gain)
    {
        if (hallReturns == null || hallSends == null) return AKRESULT.AK_Fail;
        for (int i = 0; i < hallReturns.Length; i++)
            hallSends.Set(i, hallReturns[i], AkUnitySoundEngine.GetIDFromString(HallReturns[i].Bus), gain * HallReturns[i].Gain);
        return hallSends.Apply(emitter, gain > 0 ? hallReturns.Length : 0);
    }

    private void DisposeHall()
    {
        hallSends?.Dispose();
        hallSends = null;
        if (hallReturns != null) foreach (var node in hallReturns) if (node != null) Destroy(node);
        hallReturns = null;
        hallBank?.Dispose();
        hallBank = null;
    }

}

// Wwise's Unity AkAuxSendArray is capped at four entries. The SDK accepts a variable-size
// array, so use its exported setters/size instead of assuming a native struct layout.
internal sealed class HallSendBuffer : IDisposable
{
    [DllImport("AkUnitySoundEngine", EntryPoint = "CSharp_AkAuxSendValue_Set")]
    private static extern void SetValue(IntPtr value, ulong listener, uint bus, float gain);
    [DllImport("AkUnitySoundEngine", EntryPoint = "CSharp_SetGameObjectAuxSendValues")]
    private static extern int SetValues(ulong emitter, IntPtr values, uint count);
    private IntPtr buffer;
    private readonly int stride = AkAuxSendValue.GetSizeOf();
    private readonly int capacity;
    public HallSendBuffer(int count)
    {
        if (count < 1) throw new ArgumentOutOfRangeException(nameof(count));
        capacity = count;
        buffer = Marshal.AllocHGlobal(checked(stride * count));
    }
    public void Set(int i, GameObject listener, uint bus, float gain)
    {
        if (buffer == IntPtr.Zero) throw new ObjectDisposedException(nameof(HallSendBuffer));
        if ((uint)i >= capacity) throw new ArgumentOutOfRangeException(nameof(i));
        SetValue(IntPtr.Add(buffer, i * stride), AkUnitySoundEngine.GetAkGameObjectID(listener), bus, gain);
    }
    public AKRESULT Apply(GameObject emitter, int count)
    {
        if (buffer == IntPtr.Zero) throw new ObjectDisposedException(nameof(HallSendBuffer));
        if ((uint)count > capacity) throw new ArgumentOutOfRangeException(nameof(count));
        return (AKRESULT)SetValues(AkUnitySoundEngine.GetAkGameObjectID(emitter), buffer, (uint)count);
    }
    public void Dispose() { if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer); buffer = IntPtr.Zero; }
}
