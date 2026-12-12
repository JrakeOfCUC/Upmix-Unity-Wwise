using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Collections;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

// Run in a disposable batch Editor session; never saves the opened scene.
public class HallPresetSmoke
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
    private static object Call(object player, string name, params object[] args) =>
        player.GetType().GetMethod(name, Flags).Invoke(player, args);
    private static object Field(object player, string name) => player.GetType().GetField(name, Flags).GetValue(player);
    private static void Require(bool value, string message) { if (!value) throw new Exception(message); }
    private static uint[] PlaybackIds(SpatialStemPlayer player)
    {
        var stems = (Array)Field(player, "stems");
        var ids = new uint[stems.Length];
        for (int i = 0; i < ids.Length; i++)
        {
            object stem = stems.GetValue(i);
            ids[i] = (uint)stem.GetType().GetField("playingId").GetValue(stem);
        }
        return ids;
    }
    private static void Pump()
    {
        for (int i = 0; i < 8; i++) { AkSoundEngineController.Instance.LateUpdate(); Thread.Sleep(30); }
    }
    [DllImport("AkUnitySoundEngine", EntryPoint = "CSharp_GetGameObjectAuxSendValues")]
    private static extern int GetSends(ulong emitter, IntPtr values, ref uint count);

    [UnityTest]
    public IEnumerator EndToEnd()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        yield return new EnterPlayMode();
        for (int i = 0; i < 30; i++) yield return null;
        Verify();
        yield return new ExitPlayMode();
    }

    private static void VerifyBankOwnership(SpatialStemPlayer player)
    {
        // Select a bank outside the scene's current playback set.
        string bank = Field(player, "layoutSong").ToString() == "FurElise" ? "Stems_GloriousYears" : "Stems_FurElise";
        var load = player.GetType().Assembly.GetType("LoadedSoundBank").GetMethod("Load");
        object[] args = { bank, null };
        using (var owner = (IDisposable)load.Invoke(null, args))
        {
            Require((AKRESULT)args[1] == AKRESULT.AK_Success, "Expected a fresh bank load");
            using (var borrower = (IDisposable)load.Invoke(null, args))
                Require((AKRESULT)args[1] == AKRESULT.AK_BankAlreadyLoaded, "Expected a borrowed bank");
            using (var probe = (IDisposable)load.Invoke(null, args))
                Require((AKRESULT)args[1] == AKRESULT.AK_BankAlreadyLoaded, "Borrower released the owner's bank");
        }
        using (var probe = (IDisposable)load.Invoke(null, args))
            Require((AKRESULT)args[1] == AKRESULT.AK_Success, "Owner did not release the bank");
    }

    private static void Verify()
    {
        Require(AkUnitySoundEngine.IsInitialized(), "Wwise initialization failed");
        var player = UnityEngine.Object.FindObjectOfType<SpatialStemPlayer>();
        var camera = Camera.main;
        Require(camera.GetComponent<ListenerCameraController>().InHall, "Hall missing in play mode");
        Require(camera.transform.position == ConcertHall.FrontSeat, "Listener origin changed");
        Require(ConcertHall.ListeningPosition(ConcertHall.Balcony, true) == ConcertHall.Balcony,
            "Balcony outside listening area");
        var markers = UnityEngine.Object.FindObjectsOfType<SpatialStemLabel>();
        Require(markers.Length > 0, "Missing source markers");
        var before = PlaybackIds(player);
        player.SetClearView(true);
        foreach (var marker in markers)
            Require(!marker.enabled && marker.GetComponent<MeshRenderer>().forceRenderingOff, "Marker still visible");
        player.SetClearView(false);
        foreach (var marker in markers)
            Require(marker.enabled && !marker.GetComponent<MeshRenderer>().forceRenderingOff, "Marker not restored");
        Require(Array.TrueForAll(PlaybackIds(player), id => Array.IndexOf(before, id) >= 0), "Clear view changed playback");
        Call(player, "EnterEditor");
        Call(player, "EnterOverview");
        Require(camera.orthographic, "Plan view missing");
        Call(player, "ExitEditor");
        Require(!camera.orthographic && camera.transform.position == ConcertHall.FrontSeat, "Plan view changed listener");
        VerifyBankOwnership(player);
        Pump();
        var song = Field(player, "layoutSong");
        object initial = Call(player, "CaptureLayout");
        var preset = Call(player, "MakeHallLayout", song);
        var invalid = JsonUtility.FromJson(JsonUtility.ToJson(preset), preset.GetType());
        var invalidEntries = (Array)invalid.GetType().GetField("objects").GetValue(invalid);
        var lastEntry = invalidEntries.GetValue(invalidEntries.Length - 1);
        lastEntry.GetType().GetField("sourceSong").SetValue(lastEntry, "UnknownSong");
        var originalIds = PlaybackIds(player);
        Require(!(bool)Call(player, "InstallLayout", invalid, song, false, true), "Invalid layout was accepted");
        Require(JsonUtility.ToJson(Call(player, "CaptureLayout")) == JsonUtility.ToJson(initial),
            "Rejected layout changed live objects");
        var liveIds = PlaybackIds(player);
        Require(originalIds.Length == liveIds.Length, "Rejected layout changed playback count");
        for (int i = 0; i < originalIds.Length; i++)
            Require(originalIds[i] == liveIds[i], "Rejected layout replaced a live playback ID");
        Require(Field(player, "hallReturns") == null, "Rejected layout allocated hall returns");
        Require((bool)Call(player, "InstallLayout", preset, song, false, true), "Apply failed: " + Field(player, "switchError"));
        Pump();
        Require((bool)Field(player, "hallPreset"), "Preset flag not set");
        var returns = (GameObject[])Field(player, "hallReturns");
        Require(returns.Length == 8, "Missing returns");
        var stems = (Array)Field(player, "stems");
        Require(stems.Length == 8, "Missing stage objects");
        object instrumental = stems.GetValue(7);
        Require((bool)instrumental.GetType().GetField("muted").GetValue(instrumental), "Instrumental must be muted");
        object first = stems.GetValue(0);
        var emitter = (GameObject)first.GetType().GetField("emitter").GetValue(first);
        Require(emitter.transform.position == new Vector3(0,1.6f,-6), "Wrong vocal position");
        IntPtr buffer = Marshal.AllocHGlobal(AkAuxSendValue.GetSizeOf() * 8);
        try
        {
            uint count = 8;
            Require((AKRESULT)GetSends(AkUnitySoundEngine.GetAkGameObjectID(emitter), buffer, ref count) == AKRESULT.AK_Success && count == 8,
                "Wwise did not register all eight sends");
            player.GetType().GetField("bypassRoom", Flags).SetValue(player, true);
            Call(player, "ApplyMix"); Pump(); count = 8;
            GetSends(AkUnitySoundEngine.GetAkGameObjectID(emitter), buffer, ref count);
            Require(count == 0, "Bypass left active sends");
            player.GetType().GetField("bypassRoom", Flags).SetValue(player, false);
        }
        finally { Marshal.FreeHGlobal(buffer); }
        string json = JsonUtility.ToJson(Call(player, "CaptureLayout"));
        Require(json.Contains("\"hallPreset\":true"), "Save lost preset");
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".spatial.json");
        object saved;
        try
        {
            // Exercise creation and replacement using the same serializer as the editor UI.
            var save = preset.GetType().GetMethod("Save");
            save.Invoke(initial, new object[] { path });
            save.Invoke(preset, new object[] { path });
            saved = preset.GetType().GetMethod("Load").Invoke(null, new object[] { path });
            Require(JsonUtility.ToJson(saved) == JsonUtility.ToJson(preset), "Disk layout round trip changed fields");
        }
        finally { File.Delete(path); }
        Require((bool)Call(player, "InstallLayout", saved, song, false, true), "Round trip failed");
        Pump();
        uint[] beforeAppend = PlaybackIds(player);
        var oneTrack = JsonUtility.FromJson(JsonUtility.ToJson(saved), saved.GetType());
        var entriesField = oneTrack.GetType().GetField("objects");
        var entries = (Array)entriesField.GetValue(oneTrack);
        var single = Array.CreateInstance(entries.GetType().GetElementType(), 1);
        single.SetValue(entries.GetValue(0), 0);
        entriesField.SetValue(oneTrack, single);
        Require((bool)Call(player, "InstallLayout", oneTrack, song, true, true), "Append failed");
        var appended = PlaybackIds(player);
        Require(appended.Length == beforeAppend.Length + 1 && appended[beforeAppend.Length] != 0,
            "Appended emitter has no playback");
        Call(player, "RemoveTrack", beforeAppend.Length);
        var remaining = PlaybackIds(player);
        Require(remaining.Length == beforeAppend.Length, "Removal changed track count");
        for (int i = 0; i < remaining.Length; i++)
            Require(remaining[i] == beforeAppend[i], "Append/remove replaced a neighboring playback ID");
        Pump();
        Call(player, "SetPaused", true);
        Require((bool)Call(player, "InstallLayout", saved, song, false, true), "Paused application failed");
        Require((bool)Field(player, "paused"), "Preset lost paused state");
        Pump();
        var secondSong = "SeeYouAgain";
        Call(player, "SwitchSong", 0, secondSong);
        var switched = (Array)Field(player, "stems");
        Require(switched.GetValue(0).GetType().GetField("song").GetValue(switched.GetValue(0)).Equals(secondSong),
            "Single-track switch failed: " + Field(player, "switchError"));
        Require(switched.GetValue(1).GetType().GetField("song").GetValue(switched.GetValue(1)).Equals(song),
            "Single-track switch changed its neighbor");
        Call(player, "SwitchSong", -1, secondSong);
        Pump();
        Require((bool)Field(player, "hallPreset") && Field(player, "layoutSong").ToString() == "SeeYouAgain", "Song change lost preset");
        // Restore on the new song, and exercise legacy v1 loading.
        initial.GetType().GetField("song").SetValue(initial, "SeeYouAgain");
        initial.GetType().GetField("version").SetValue(initial, 1);
        Require((bool)Call(player, "InstallLayout", initial, Field(player, "layoutSong"), false, false), "Legacy restore failed");
        Require(!(bool)Field(player, "hallPreset"), "Restore left hall routing enabled");
        AkUnitySoundEngine.StopAll(); Pump();
        Debug.Log("HALL_PRESET_SMOKE_PASS: apply during playback, eight native sends, bypass, JSON round-trip, paused apply, song switch, legacy restore.");
    }
}
