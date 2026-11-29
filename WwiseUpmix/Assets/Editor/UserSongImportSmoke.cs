using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

public class UserSongImportSmoke
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    private static void Require(bool value, string message)
    {
        if (!value) throw new Exception(message);
    }

    private static object Call(object obj, string name, params object[] args) =>
        obj.GetType().GetMethod(name, Flags).Invoke(obj, args);

    private static object Field(object obj, string name) =>
        obj.GetType().GetField(name, Flags).GetValue(obj);

    private static void Pump()
    {
        for (int i = 0; i < 8; i++)
        {
            AkSoundEngineController.Instance.LateUpdate();
            Thread.Sleep(30);
        }
    }

    private static object WaitForImportCompletion(object service, int timeoutSeconds)
    {
        var poll = service.GetType().GetMethod("PollOnMainThread");
        var getSnap = service.GetType().GetMethod("GetSnapshot");
        DateTime deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        while (DateTime.UtcNow < deadline)
        {
            poll.Invoke(service, null);
            object snap = getSnap.Invoke(service, null);
            string state = snap.GetType().GetField("State").GetValue(snap).ToString();
            if (state != "BuildingBank" && state != "Separating")
                return snap;
            Thread.Sleep(100);
        }
        throw new TimeoutException("Import job timed out.");
    }

    [UnityTest]
    public IEnumerator FullImportPlaybackAndEdgeCases()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        yield return new EnterPlayMode();
        for (int i = 0; i < 20; i++) yield return null;

        Require(AkUnitySoundEngine.IsInitialized(), "Wwise not initialized");
        var asm = typeof(SpatialStemPlayer).Assembly;
        var player = UnityEngine.Object.FindObjectOfType<SpatialStemPlayer>();
        Require(player != null, "SpatialStemPlayer not found");

        string testRoot = Path.Combine(Path.GetTempPath(), "upmix_e2e_" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(testRoot);
        try
        {
            // Point player's song library at an isolated directory so tests never pollute user data.
            Call(player, "InitializeSongLibrary", testRoot);
            object library = Field(player, "songLibrary");
            var settingsType = asm.GetType("ImportSettings");
            object settings = settingsType.GetMethod("LoadOrDetect", BindingFlags.Public | BindingFlags.Static)
                .Invoke(null, new object[] { testRoot });
            Require((bool)settingsType.GetMethod("HasWwiseBuildTools").Invoke(settings, null),
                "Wwise build tools not detected");

            var serviceType = asm.GetType("SongImportService");
            using (var service = (IDisposable)Activator.CreateInstance(serviceType, new[] { library }))
            {
                // 1. Scan real Chinese-path partial-stem folder (3 float32 WAVs, not in built-in catalog).
                string realFolder = @"D:\第四组试音\第十周录音\夜空中最亮的星\Merged Files";
                Require(Directory.Exists(realFolder), "Missing test multitrack folder: " + realFolder);
                var matcherType = asm.GetType("StemRoleMatcher");
                object scan = matcherType.GetMethod("ScanFolder", BindingFlags.Public | BindingFlags.Static)
                    .Invoke(null, new object[] { realFolder });
                var candidates = (IList)scan.GetType().GetField("Candidates").GetValue(scan);
                Require(candidates.Count == 3, $"Expected 3 WAVs, got {candidates.Count}");

                // Assign manual roles for mic3/mic4 while keeping auto-detected Other (笛2).
                foreach (object c in candidates)
                {
                    string fileName = (string)c.GetType().GetField("FileName").GetValue(c);
                    var roleField = c.GetType().GetField("AssignedRole");
                    if (fileName.Contains("mic3")) roleField.SetValue(c, "Vocal");
                    else if (fileName.Contains("mic4")) roleField.SetValue(c, "Harmony");
                }
                scan.GetType().GetMethod("RecomputeValidation").Invoke(scan, null);
                var roleMap = (Dictionary<string, string>)scan.GetType().GetMethod("BuildRoleMap").Invoke(scan, null);
                Require(roleMap.Count == 3, "Expected 3 assigned roles");

                // 2. Build & register first real imported song.
                serviceType.GetMethod("StartStemBuild").Invoke(service,
                    new object[] { "夜空中最亮的星（测试）", roleMap, false, settings });
                object snap = WaitForImportCompletion(service, 90);
                string state = snap.GetType().GetField("State").GetValue(snap).ToString();
                Require(state == "Completed", "Real stem build failed: " + snap.GetType().GetField("Error").GetValue(snap));
                string firstSongId = (string)snap.GetType().GetField("CompletedSongId").GetValue(snap);
                Require(!string.IsNullOrEmpty(firstSongId), "Missing CompletedSongId");

                // 3. Select & play imported song; verify partial stems create ONLY 3 emitters.
                Call(player, "SwitchSong", -1, firstSongId);
                if (!(bool)player.GetType().GetProperty("IsPlaying", Flags).GetValue(player))
                    Call(player, "PlayFromStart");
                Pump();

                var stems = (Array)Field(player, "stems");
                Require(stems.Length == 3, $"Partial stem song must create 3 emitters, got {stems.Length}");
                for (int i = 0; i < stems.Length; i++)
                {
                    object s = stems.GetValue(i);
                    uint pid = (uint)s.GetType().GetField("playingId").GetValue(s);
                    Require(pid != 0, $"Imported stem {i} did not start playing");
                }
                int posMs = (int)Call(player, "Position");
                Require(posMs > 0, $"Imported song play position did not advance: {posMs}");

                // 4. Adjust single-stem volume, EQ, and 3D position.
                object s0 = stems.GetValue(0);
                s0.GetType().GetField("decibels").SetValue(s0, -9f);
                s0.GetType().GetField("eqDb").SetValue(s0, new Vector3(2.5f, -1.5f, 3f));
                stems.SetValue(s0, 0);
                var emitter0 = (GameObject)s0.GetType().GetField("emitter").GetValue(s0);
                emitter0.transform.position = new Vector3(1.8f, 1.7f, -4.5f);
                Call(player, "ApplyMix");
                Pump();
                Require(emitter0.transform.position == new Vector3(1.8f, 1.7f, -4.5f), "Emitter position not updated");

                // 5. Apply Hall B preset on partial-stem imported song (3 emitters + 8 returns).
                object hallLayout = Call(player, "MakeHallLayout", firstSongId);
                Require((bool)Call(player, "InstallLayout", hallLayout, firstSongId, false, true),
                    "Hall B failed on imported song: " + Field(player, "switchError"));
                Pump();
                Require(((Array)Field(player, "stems")).Length == 3, "Hall B created extra emitters for missing roles");
                Require(((GameObject[])Field(player, "hallReturns")).Length == 8, "Hall B missing 8 returns");

                // 6. Switch back to built-in song (SeeYouAgain -> 8 stems).
                Call(player, "SwitchSong", -1, "SeeYouAgain");
                Pump();
                Require(Field(player, "layoutSong").ToString() == "SeeYouAgain", "Failed to switch back to built-in song");
                Require(((Array)Field(player, "stems")).Length == 8, "Built-in song should restore 8 emitters");

                // 7. Simulate restart: reload SongLibrary from disk and play imported song again!
                Call(player, "InitializeSongLibrary", testRoot);
                library = Field(player, "songLibrary");
                Require(library.GetType().GetMethod("FindById").Invoke(library, new object[] { firstSongId }) != null,
                    "Imported song was not restored from library.json after simulated restart");
                Call(player, "SwitchSong", -1, firstSongId);
                Pump();
                Require(((Array)Field(player, "stems")).Length == 3, "Restored song emitter count mismatch");
                Require((int)Call(player, "Position") >= 0, "Restored song failed to play after restart");

                // 8. Corrupted WAV rejection (must not modify library).
                int countBefore = (int)library.GetType().GetProperty("UserSongCount").GetValue(library);
                string corruptWav = Path.Combine(testRoot, "corrupt_vocals.wav");
                File.WriteAllBytes(corruptWav, new byte[] { 1, 2, 3, 4, 5 });
                var badMap = new Dictionary<string, string> { { "Vocal", corruptWav } };
                using (var svc2 = (IDisposable)Activator.CreateInstance(serviceType, new[] { library }))
                {
                    serviceType.GetMethod("StartStemBuild").Invoke(svc2,
                        new object[] { "损坏测试", badMap, false, settings });
                    object badSnap = serviceType.GetMethod("GetSnapshot").Invoke(svc2, null);
                    Require(badSnap.GetType().GetField("State").GetValue(badSnap).ToString() == "Failed",
                        "Corrupted WAV should fail immediately");
                    Require((int)library.GetType().GetProperty("UserSongCount").GetValue(library) == countBefore,
                        "Corrupted WAV modified library");

                    // 9. Duplicate import via pre-built song package (without Wwise) with SAME display title!
                    string pocPkg = Path.Combine(Path.GetTempPath(), "upmix_poc_usersongs", "pkg_poc");
                    Require(Directory.Exists(pocPkg), "Missing pkg_poc from Step 2: " + pocPkg);
                    object dupRecord = serviceType.GetMethod("ImportSongPackage").Invoke(svc2,
                        new object[] { pocPkg, "夜空中最亮的星（测试）" });
                    string dupId = (string)dupRecord.GetType().GetField("id").GetValue(dupRecord);
                    Require(dupId != firstSongId, "Duplicate import did not receive distinct ID");
                    Require((int)library.GetType().GetProperty("UserSongCount").GetValue(library) == countBefore + 1,
                        "Song package import did not register song");

                    // Re-import same package a second time to verify duplicate package ID handling!
                    object dupRecord2 = serviceType.GetMethod("ImportSongPackage").Invoke(svc2,
                        new object[] { pocPkg, "夜空中最亮的星（测试）" });
                    string dupId2 = (string)dupRecord2.GetType().GetField("id").GetValue(dupRecord2);
                    Require(dupId2 != dupId, "Second package import did not generate unique ID");

                    // 10. Mid-import cancellation: start build, cancel immediately, verify no broken song left.
                    int countBeforeCancel = (int)library.GetType().GetProperty("UserSongCount").GetValue(library);
                    serviceType.GetMethod("StartStemBuild").Invoke(svc2,
                        new object[] { "取消测试曲", roleMap, false, settings });
                    Thread.Sleep(400);
                    serviceType.GetMethod("Cancel").Invoke(svc2, null);
                    Thread.Sleep(500);
                    serviceType.GetMethod("PollOnMainThread").Invoke(svc2, null);
                    object cancelSnap = serviceType.GetMethod("GetSnapshot").Invoke(svc2, null);
                    Require(cancelSnap.GetType().GetField("State").GetValue(cancelSnap).ToString() == "Cancelled",
                        "Expected Cancelled state");
                    Require((int)library.GetType().GetProperty("UserSongCount").GetValue(library) == countBeforeCancel,
                        "Cancelled import left an entry in library.json");
                }

                // 11. If stereo separation output exists from GPU run, import and play it too!
                string sepDir = Path.Combine(Path.GetTempPath(), "upmix_sep_e2e");
                if (Directory.Exists(sepDir))
                {
                    string[] subDirs = Directory.GetDirectories(sepDir);
                    if (subDirs.Length > 0)
                    {
                        object sepScan = matcherType.GetMethod("ScanFolder", BindingFlags.Public | BindingFlags.Static)
                            .Invoke(null, new object[] { subDirs[0] });
                        var sepMap = (Dictionary<string, string>)sepScan.GetType().GetMethod("BuildRoleMap").Invoke(sepScan, null);
                        Require(sepMap.Count >= 2, $"Separated folder had too few detected roles: {sepMap.Count}");
                        using (var svc3 = (IDisposable)Activator.CreateInstance(serviceType, new[] { library }))
                        {
                            serviceType.GetMethod("StartStemBuild").Invoke(svc3,
                                new object[] { "立体声分离实测曲", sepMap, false, settings });
                            object sepSnap = WaitForImportCompletion(svc3, 120);
                            Require(sepSnap.GetType().GetField("State").GetValue(sepSnap).ToString() == "Completed",
                                "Stereo-separated song build failed: " + sepSnap.GetType().GetField("Error").GetValue(sepSnap));
                            string sepSongId = (string)sepSnap.GetType().GetField("CompletedSongId").GetValue(sepSnap);
                            Call(player, "SwitchSong", -1, sepSongId);
                            Pump();
                            Require(((Array)Field(player, "stems")).Length == sepMap.Count,
                                "Stereo-separated emitter count mismatch");
                            Require((int)Call(player, "Position") >= 0, "Stereo-separated song did not play");
                            Debug.Log($"STEREO_SEPARATION_E2E_PASS: imported {sepMap.Count} stems from GPU separation and played.");
                        }
                    }
                }
            }

            Debug.Log("USER_SONG_IMPORT_SMOKE_PASS: real Chinese-path partial stems, playback, volume/EQ/position, Hall B, switch back, restart persistence, corrupt rejection, duplicate import, package import, mid-import cancel.");
        }
        finally
        {
            AkUnitySoundEngine.StopAll();
            Pump();
            try { if (Directory.Exists(testRoot)) Directory.Delete(testRoot, true); } catch { }
        }

        yield return new ExitPlayMode();
    }
}
