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
    [DllImport("AkUnitySoundEngine", EntryPoint = "CSharp_AkAuxSendValue_auxBusID_get")]
    private static extern uint BusAt(IntPtr value);

    private static uint[] ReadBuses(GameObject emitter)
    {
        int stride = AkAuxSendValue.GetSizeOf();
        uint count = 16;
        IntPtr data = Marshal.AllocHGlobal(stride * (int)count);
        try
        {
            Require((AKRESULT)GetSends(AkUnitySoundEngine.GetAkGameObjectID(emitter), data, ref count)
                == AKRESULT.AK_Success, "Could not read sends");
            var result = new uint[count];
            for (int i = 0; i < count; i++) result[i] = BusAt(IntPtr.Add(data, i * stride));
            return result;
        }
        finally { Marshal.FreeHGlobal(data); }
    }

    [UnityTest]
    public IEnumerator DynamicAcoustics()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        yield return new EnterPlayMode();
        for (int i = 0; i < 30; i++) yield return null;
        var player = UnityEngine.Object.FindObjectOfType<SpatialStemPlayer>();
        var camera = Camera.main;
        var song = Field(player, "layoutSong");
        Require(Field(player, "acoustics") != null, "Aurelia must be the default when provisioned");
        VerifyModelStage(player, song);
        var layout = Call(player, "MakeHallLayout", song);
        Require((bool)Call(player, "InstallLayout", layout, song, false, true), "Stage setup failed");
        var original = PlaybackIds(player);
        Require((bool)Call(player, "SetAcoustics", true), "Acoustics unavailable: " + Field(player, "switchError"));
        Call(player, "ApplyMix");
        Pump();
        var tracks = (Array)Field(player, "stems");
        GameObject Emitter(int index) => (GameObject)tracks.GetValue(index).GetType().GetField("emitter").GetValue(tracks.GetValue(index));
        var vocal = Emitter(0);
        var front = ReadBuses(vocal);
        uint Bus(string name) => AkUnitySoundEngine.GetIDFromString("Aurelia" + name);
        Require(Array.IndexOf(front, Bus("Late")) >= 0 && Array.IndexOf(front, Bus("Tap36")) >= 0 &&
            Array.IndexOf(front, Bus("Tap37")) >= 0, "Front wall interpolation or late send missing");
        Require(ReadBuses(Emitter(7)).Length == 0, "Muted instrumental leaked");
        var start = vocal.transform.position;
        vocal.transform.position = start + Vector3.right * 3;
        yield return new WaitForSecondsRealtime(.12f);
        Pump();
        var offset = ReadBuses(vocal);
        Require(Array.IndexOf(offset, Bus("Tap25")) >= 0 && Array.IndexOf(offset, Bus("Tap42")) >= 0,
            "Source motion did not update side-wall delays");
        vocal.transform.position = start;
        var driver = camera.GetComponent<ListenerCameraController>();
        Call(driver, "Reference", true);
        yield return new WaitForSecondsRealtime(.12f);
        Pump();
        var balcony = ReadBuses(vocal);
        Require(Array.IndexOf(balcony, Bus("Tap36")) < 0 && balcony.Length > 1, "Balcony paths unchanged");
        Call(driver, "Bookmark", 1, true);
        Call(driver, "Reference", false);
        Call(driver, "ToggleSeat");
        Call(driver, "Sit", 6, 13);
        yield return new WaitForSecondsRealtime(.12f);
        Pump();
        var middle = ReadBuses(vocal);
        Require(middle.Length > 1 && string.Join(",", middle) != string.Join(",", balcony),
            "Seat selection did not refresh acoustic paths");
        Call(driver, "Bookmark", 1, false);
        yield return new WaitForSecondsRealtime(.12f);
        Pump();
        Require(string.Join(",", ReadBuses(vocal)) == string.Join(",", balcony), "Bookmark did not restore acoustic paths");
        var saved = Call(player, "CaptureLayout");
        Require(JsonUtility.ToJson(saved).Contains("\"reflectionProfile\":1"), "Profile not saved");
        player.GetType().GetField("bypassReflections", Flags).SetValue(player, true);
        Call(player, "ApplyMix"); Pump();
        var late = ReadBuses(vocal);
        Require(late.Length == 1 && late[0] == Bus("Late"), "Early bypass must retain only late reverb");
        player.GetType().GetField("bypassRoom", Flags).SetValue(player, true);
        Call(player, "ApplyMix"); Pump();
        Require(ReadBuses(vocal).Length == 0, "Room bypass leaked");
        Require(string.Join(",", original) == string.Join(",", PlaybackIds(player)), "Toggling re-posted songs");
        Require((bool)Call(player, "InstallLayout", saved, song, false, true), "Profile restore failed");
        Call(player, "SwitchSong", -1, "SeeYouAgain");
        Pump();
        tracks = (Array)Field(player, "stems");
        Require(Field(player, "acoustics") != null && (string)Field(player, "layoutSong") == "SeeYouAgain" &&
            ReadBuses(Emitter(0)).Length > 1,
            "Song switch lost routing");
        Call(player, "SetAcoustics", false);
        Call(player, "ApplyMix"); Pump();
        tracks = (Array)Field(player, "stems");
        Require(ReadBuses(Emitter(0)).Length == 8, "Legacy Hall B not restored");
        string probe = Path.GetFullPath("Library/AureliaBuild/" + AkBasePathGetter.GetPlatformName());
        if (File.Exists(Path.Combine(probe, "AureliaProbe.bnk")))
        {
            AkUnitySoundEngine.StopAll();
            camera.transform.position = ConcertHall.FrontSeat;
            Require((bool)Call(player, "SetAcoustics", true), "Could not reactivate geometry");
            Call(player, "ApplyMix");
            yield return null;
            CapturePulse(probe, Emitter(0), player);
        }
        Debug.Log($"AURELIA_PASS: front {front.Length}, balcony {balcony.Length}, early bypass 1, full bypass 0");
        yield return new ExitPlayMode();
    }

    private static void VerifyModelStage(SpatialStemPlayer player, object song)
    {
        Pump();
        var tracks = (Array)Field(player, "stems");
        Require(tracks.Length == 8 && (int)Field(player, "roomPreset") == 1, "Wrong startup mix");
        object Get(int i, string key) => tracks.GetValue(i).GetType().GetField(key).GetValue(tracks.GetValue(i));
        var scales = new System.Collections.Generic.HashSet<float>();
        for (int i = 0; i < tracks.Length; i++)
        {
            var origin = (StageSource)Get(i, "anchor");
            var emitter = (GameObject)Get(i, "emitter");
            Require(origin && origin.track == (string)Get(i, "eventName") &&
                origin.transform.position == emitter.transform.position && origin.transform.position.z > ConcertHall.Lip,
                "Unbound startup voice " + i);
            scales.Add(emitter.GetComponent<AkGameObj>().ScalingFactor);
            Require((bool)Get(i, "muted") == (i == 7) && (ReadBuses(emitter).Length == 0) == (i == 7),
                "Startup backing overlap or lost instrument " + i);
        }
        Require(scales.Count >= 7, "Per-instrument ranges lost");
        var piano = (StageSource)Get(5, "anchor");
        var start = piano.transform.position;
        piano.transform.position += Vector3.right * .35f;
        Call(player, "LateUpdate");
        Require(((GameObject)Get(5, "emitter")).transform.position == piano.transform.position, "Model motion lost");
        Call(player, "SelectEmitter", 5);
        player.GetType().GetField("editX", Flags).SetValue(player, "-2.58");
        Call(player, "ApplyEmitterPosition");
        piano.transform.position = start;
        Call(player, "LateUpdate");
        Require(Get(5, "anchor") == null && Mathf.Abs(((GameObject)Get(5, "emitter")).transform.position.x + 2.58f) < .001f,
            "Position edit was overridden by model");
        var layout = Call(player, "CaptureLayout");
        var copy = JsonUtility.FromJson(JsonUtility.ToJson(layout), layout.GetType());
        Require((bool)Call(player, "InstallLayout", copy, song, false, true), "Model layout restore failed");
        tracks = (Array)Field(player, "stems");
        Require(Get(5, "anchor") == null && Get(0, "anchor") != null, "Binding flags lost");
        Call(player, "SwitchSong", -1, "FurElise");
        tracks = (Array)Field(player, "stems");
        Require(tracks.Length == 7 && Get(4, "anchor") != null && (bool)Get(6, "muted"), "Partial song mapping");
        Call(player, "SwitchSong", -1, song);
        tracks = (Array)Field(player, "stems");
        Require(tracks.Length == 8 && Get(5, "anchor") != null && (bool)Get(7, "muted"), "Song switch lost stage");
        var record = Activator.CreateInstance(player.GetType().Assembly.GetType("SongRecord"));
        record.GetType().GetField("roles").SetValue(record, new[] { "Vocal", "Instrumental" });
        record.GetType().GetField("muteInstrumentalByDefault").SetValue(record, true);
        Require(!(bool)record.GetType().GetMethod("DefaultMute").Invoke(record, new object[] { "Instrumental" }),
            "Two-track song lost its only backing");
        Pump();
        Debug.Log("STAGE_PASS: eight anchors, seven ranges, dry/wet mute, editor detach, restore, partial song and backing");
    }

    private static void CapturePulse(string folder, GameObject emitter, SpatialStemPlayer player)
    {
        Require(AkUnitySoundEngine.AddBasePath(folder) == AKRESULT.AK_Success, "Probe base path");
        var load = player.GetType().Assembly.GetType("LoadedSoundBank").GetMethod("Load");
        object[] args = { "AureliaProbe", null };
        using (var bank = (IDisposable)load.Invoke(null, args))
        {
            Require(bank != null, "Probe bank load");
            bool suspend = AkWwiseInitializationSettings.Instance.SuspendAudioDuringFocusLoss;
            AkWwiseInitializationSettings.Instance.SuspendAudioDuringFocusLoss = false;
            AkUnitySoundEngine.WakeupFromSuspend();
            try
            {
                void Render(int frames)
                {
                    for (int i = 0; i < frames; i++)
                    {
                        AkUnitySoundEngine.RenderAudio(true);
                        Thread.Sleep(20);
                    }
                }
                Render(150); // Flush music and existing tails before a synthetic impulse.
                foreach (string mode in new[] { "full", "late", "dry", "right", "balcony",
                    "stage", "bass", "guitar", "rear" })
                {
                    if (mode == "stage")
                    {
                        var song = Field(player, "layoutSong");
                        Require((bool)Call(player, "InstallLayout", Call(player, "BuildDefaultLayout", song),
                            song, false, false), "Probe stage restore");
                        AkUnitySoundEngine.StopAll();
                        var lead = ((Array)Field(player, "stems")).GetValue(0);
                        emitter = (GameObject)lead.GetType().GetField("emitter").GetValue(lead);
                        Render(150);
                    }
                    bool cabinet = mode == "bass" || mode == "guitar" || mode == "rear";
                    if (cabinet)
                    {
                        var track = ((Array)Field(player, "stems")).GetValue(mode == "bass" ? 2 : 4);
                        emitter = (GameObject)track.GetType().GetField("emitter").GetValue(track);
                        var anchor = (StageSource)track.GetType().GetField("anchor").GetValue(track);
                        anchor.transform.SetPositionAndRotation(new Vector3(0, 1, -3),
                            Quaternion.Euler(0, mode == "rear" ? 180 : 0, 0));
                        Call(player, "LateUpdate");
                    }
                    Vector3 ear = mode == "right" ? ConcertHall.FrontSeat + 3 * Vector3.right :
                        mode == "balcony" ? ConcertHall.Balcony : ConcertHall.FrontSeat;
                    Camera.main.transform.position = ear;
                    AkUnitySoundEngine.SetObjectPosition(Camera.main.gameObject, ear, Vector3.forward, Vector3.up);
                    player.GetType().GetField("bypassReflections", Flags).SetValue(player, mode == "late");
                    player.GetType().GetField("bypassRoom", Flags).SetValue(player, mode == "dry" || cabinet);
                    Call(player, "ApplyMix");
                    // The synchronous test loop does not yield to AkGameObj.Update.
                    foreach (var node in player.GetComponentsInChildren<AkGameObj>())
                        AkUnitySoundEngine.SetObjectPosition(node.gameObject, node.transform.position,
                            node.transform.forward, node.transform.up);
                    Render(15);
                    string file = Path.GetFullPath($"Logs/aurelia-{mode}.wav");
                    Require(AkUnitySoundEngine.StartOutputCapture(file) == AKRESULT.AK_Success, "Capture failed");
                    try
                    {
                        Require(AkUnitySoundEngine.PostEvent("Play_AureliaPulse", emitter) != 0, "Impulse post failed");
                        Render(130);
                    }
                    finally { AkUnitySoundEngine.StopOutputCapture(); }
                    Render(20);
                    Require(new FileInfo(file).Length > 10000, "No audio in " + file);
                }
            }
            finally { AkWwiseInitializationSettings.Instance.SuspendAudioDuringFocusLoss = suspend; }
        }
    }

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

    private static void VerifyListener(Camera camera)
    {
        var driver = camera.GetComponent<ListenerCameraController>();
        var rig = UnityEngine.Object.FindObjectOfType<ConcertHall>().GetComponentInChildren<ListeningAvatar>(true);
        Require(rig && !rig.gameObject.activeSelf, "Expected hidden first-person rig");
        void Walk(Vector2 direction, float dt, bool slow = false) => Call(driver, "Move", direction, dt, slow);
        Walk(Vector2.down, .02f);
        Require(camera.transform.position.y > 1 && camera.transform.position.y < 1.06f, "Sudden jump on stand");
        Call(driver, "Reference", false);
        Walk(Vector2.down, 3);
        var aisle = camera.transform.position;
        Require(Mathf.Abs(aisle.z + 14.5f) < .01f && aisle.y > 2, "Aisle elevation or speed");
        Walk(Vector2.right, 2);
        Require(camera.transform.position.x <= .63f, "Walked through chairs");
        Call(driver, "ToggleSeat");
        Call(driver, "Sit", 5, 12);
        var seat = camera.transform.position;
        var rotation = camera.transform.rotation;
        Call(driver, "Bookmark", 0, true);
        Call(driver, "Reference", true);
        Require(camera.transform.position == ConcertHall.Balcony, "Balcony reference changed");
        Walk(Vector2.right, 1, true);
        Require(Mathf.Abs(camera.transform.position.x - .36f) < .01f, "Precision walking speed");
        Call(driver, "Bookmark", 1, true);
        Call(driver, "Bookmark", 0, false);
        Require(camera.transform.position == seat && camera.transform.rotation == rotation, "Lost seat pose");
        var third = driver.GetType().GetField("thirdPerson", Flags);
        third.SetValue(driver, true);
        Call(driver, "LateUpdate");
        Require(rig.gameObject.activeSelf && rig.GetComponentsInChildren<MeshRenderer>().Length == 12 &&
            rig.head.position == seat && camera.transform.position == seat &&
            Vector3.Distance(camera.cameraToWorldMatrix.MultiplyPoint3x4(Vector3.zero), seat) > 1,
            "Third-person view moved the listener or rig");
        third.SetValue(driver, false);
        Call(driver, "LateUpdate");
        Require(!rig.gameObject.activeSelf && Vector3.Distance(camera.cameraToWorldMatrix.MultiplyPoint3x4(Vector3.zero), seat) < .001f,
            "First-person view did not reset");
        Call(driver, "ToggleSeat");
        Require(ConcertHall.Walkable(camera.transform.position, false), "Returned to blocked aisle");
        Call(driver, "Bookmark", 1, false);
        Require(ConcertHall.Walkable(camera.transform.position, true), "Lost gallery aisle");
        Call(driver, "Reference", false);
        Walk(Vector2.up, 3);
        Require(Mathf.Abs(camera.transform.position.y - ConcertHall.StandingEar - ConcertHall.StageHeight) < .001f,
            "Stage height");
        Walk(Vector2.left, 5);
        Require(camera.transform.position.x > -3.68f, "Walked through grand piano");
        Call(driver, "Reference", false);
    }

    private static void Verify()
    {
        Require(AkUnitySoundEngine.IsInitialized(), "Wwise initialization failed");
        var player = UnityEngine.Object.FindObjectOfType<SpatialStemPlayer>();
        var camera = Camera.main;
        Require(camera.GetComponent<ListenerCameraController>().InHall, "Hall missing in play mode");
        Require(camera.transform.position == ConcertHall.FrontSeat, "Listener origin changed");
        VerifyListener(camera);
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
        Require(camera.transform.position == ConcertHall.FrontSeat, "Plan moved listener to roof");
        var screen = camera.WorldToScreenPoint(new Vector3(0, 1.6f, -6));
        var ray = camera.ScreenPointToRay(screen);
        Require(ray.direction.y < -.99f && Mathf.Abs(ray.origin.z + 6) < .01f, "Plan picking broken");
        Call(player, "ExitEditor");
        Require(!camera.orthographic && camera.transform.position == ConcertHall.FrontSeat, "Plan view changed listener");
        VerifyBankOwnership(player);
        Pump();
        Call(player, "SetAcoustics", false);
        Call(player, "EnableStageAudio", Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        Call(player, "ApplyMix");
        Pump();
        var firstTrack = ((Array)Field(player, "stems")).GetValue(0);
        var fallback = ReadBuses((GameObject)firstTrack.GetType().GetField("emitter").GetValue(firstTrack));
        Require(Field(player, "acoustics") == null && fallback.Length == 1 &&
            fallback[0] == AkUnitySoundEngine.GetIDFromString("StemHall"), "Missing bank did not fall back to StemHall");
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
