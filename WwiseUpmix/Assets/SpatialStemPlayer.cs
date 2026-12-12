using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

[DefaultExecutionOrder(100)]
public sealed partial class SpatialStemPlayer : MonoBehaviour
{
    private readonly struct SongInfo
    {
        public readonly string Title;
        public readonly int DurationMs;
        public readonly string Bank;
        public readonly string EventSuffix;
        public readonly bool HasHarmony;

        public SongInfo(string title, int durationMs, string bank, string eventSuffix, bool hasHarmony)
        {
            Title = title;
            DurationMs = durationMs;
            Bank = bank;
            EventSuffix = eventSuffix;
            HasHarmony = hasHarmony;
        }
    }

    [SerializeField, InspectorName("启动歌曲")] private Song startupSong;

    [Serializable]
    private struct Stem
    {
        public GameObject emitter;
        public string eventName;
        [NonSerialized] public float decibels;
        [NonSerialized] public bool muted;
        [NonSerialized] public bool solo;
        [NonSerialized] public string label;
        [NonSerialized] public string song;
        [NonSerialized] public uint playingId;
        [NonSerialized] public Vector3 eqDb;
        [NonSerialized] public bool bypassEq;
        [NonSerialized] public float roomSend;
        [NonSerialized] public float wetGain;
        [NonSerialized] public StageSource anchor;
        [NonSerialized] public SourceProfile profile;
        [NonSerialized] public float dryGain, appliedGain;
        public Vector3 Axis => anchor ? -anchor.transform.forward : Vector3.zero;
    }

    [SerializeField] private Stem[] stems;
    [SerializeField, Min(0.1f), InspectorName("小地图半径（米）")]
    private float minimapRadius = 6f;
    private readonly Dictionary<string, LoadedSoundBank> loadedBanks = new Dictionary<string, LoadedSoundBank>(StringComparer.Ordinal);
    private const int WholeSong = -1;
    private string switchError;
    private bool IsPlaying => catalog != null && Array.Exists(stems, stem => stem.playingId != 0);
    private bool paused;
    private int roomPreset;
    private bool bypassEffects;
    private bool bypassRoom;
    private bool bypassReflections;
    private AureliaRenderer acoustics;
    private ConcertHall concertHall;
    private readonly Dictionary<string, StageSource> stage = new Dictionary<string, StageSource>();
    private string stageWarning;
    private bool InConcertHall => concertHall && concertHall.isActiveAndEnabled;
    private bool DynamicHall => acoustics != null;
    private int venuePreset;
    private SongLibrary songLibrary;
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
    private readonly MacOutputSelector outputSelector = new MacOutputSelector();
#endif

    private static SongRecord[] BuildBuiltInSongRecords()
    {
        var records = new SongRecord[Songs.Length];
        for (int i = 0; i < Songs.Length; i++)
        {
            var info = Songs[i];
            var roles = new List<string>(8);
            foreach (string role in SongLibrary.AllRoleNames)
            {
                if (role == "Harmony" && !info.HasHarmony) continue;
                roles.Add(role);
            }
            records[i] = new SongRecord
            {
                id = ((Song)i).ToString(),
                title = info.Title,
                durationMs = info.DurationMs,
                bank = info.Bank,
                eventSuffix = info.EventSuffix,
                roles = roles.ToArray(),
                muteInstrumentalByDefault = true,
                isUserSong = false,
            };
        }
        return records;
    }

    private void InitializeSongLibrary(string customRoot = null)
    {
        string root = string.IsNullOrEmpty(customRoot) ? SongLibrary.DefaultRoot() : customRoot;
        string platform = AkBasePathGetter.GetPlatformName();
        songLibrary = new SongLibrary(root, platform, BuildBuiltInSongRecords());
        if (AkUnitySoundEngine.IsInitialized())
            songLibrary.EnsureBasePathRegistered();
    }

    private void Start()
    {
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
        AkWwiseInitializationSettings.Instance.SuspendAudioDuringFocusLoss = false;
        Application.runInBackground = true;
        // Wwise may have suspended before Start if macOS launched us in the background.
        if (!Application.isFocused && AkUnitySoundEngine.IsInitialized())
            AkUnitySoundEngine.WakeupFromSuspend();
#endif
        InitializeSongLibrary();
        concertHall = FindObjectOfType<ConcertHall>();
        string initialSongId = startupSong.ToString();
        var initialSong = songLibrary.FindById(initialSongId);
        if (InConcertHall)
        {
            foreach (var origin in concertHall.GetComponentsInChildren<StageSource>())
                stage.Add(origin.track, origin);
            EnableStageAudio(AkBasePathGetter.Get().SoundBankBasePath);
        }
        for (int i = 0; i < stems.Length; i++)
        {
            var marker = stems[i].emitter.GetComponentInChildren<SpatialStemLabel>();
            stems[i].label = marker != null ? marker.DisplayName : stems[i].emitter.name;
            stems[i].song = initialSongId;
            stems[i].profile = SourceProfile.For(stems[i].eventName);
            stems[i].roomSend = stems[i].profile.room;
            stems[i].muted = initialSong != null && initialSong.DefaultMute(SongRecord.RoleFromEvent(stems[i].eventName));
            BindSource(ref stems[i], InConcertHall);
            if (InConcertHall && !stems[i].anchor)
            {
                int slot = Array.FindIndex(HallStage, s => s.Track == stems[i].eventName);
                if (slot >= 0) stems[i].emitter.transform.position = HallStage[slot].Position;
                stageWarning = "舞台缺少发声点，请重新导入 Aurelia.hallmap";
            }
        }

        catalog = (Stem[])stems.Clone();
        layoutSong = initialSongId;
        defaultLayout = CaptureLayout();
        initialMinimapRadius = minimapRadius;

        // Ensure only emitters for roles the startup song actually has remain active.
        if (initialSong != null && initialSong.roles != null && initialSong.roles.Length < stems.Length)
        {
            var filtered = new List<Stem>(stems.Length);
            for (int i = 0; i < stems.Length; i++)
            {
                if (EventFor(stems[i], initialSongId) != null) filtered.Add(stems[i]);
                else Retire(stems[i]);
            }
            stems = filtered.ToArray();
        }

        sourceMap.Refresh(stems);
        UpdateLayoutPath();
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
        outputSelector.Initialize();
        MixerOpen = true;
#else
        if (LoadSong(initialSongId)) PlayFromStart();
#endif
    }

    private string SongTitle(string songId) => songLibrary != null ? songLibrary.DisplayTitle(songId) : (songId ?? string.Empty);

    private string EventFor(Stem stem, string songId)
    {
        var info = songLibrary != null ? songLibrary.FindById(songId) : null;
        return info != null ? info.EventNameFor(stem.eventName) : null;
    }

    private bool LoadSong(string songId)
    {
        if (string.IsNullOrEmpty(songId)) return false;
        if (loadedBanks.ContainsKey(songId)) return true;
        var info = songLibrary != null ? songLibrary.FindById(songId) : null;
        if (info == null)
        {
            switchError = $"曲库中未找到曲目：{songId}";
            Debug.LogError(switchError, this);
            return false;
        }
        if (info.isUserSong) songLibrary.EnsureBasePathRegistered();
        var bank = LoadedSoundBank.Load(info.bank, out var result);
        if (bank == null)
        {
            switchError = $"无法加载《{info.title}》：{result}";
            Debug.LogError(switchError, this);
            return false;
        }
        loadedBanks.Add(songId, bank);
        return true;
    }

    private void ReleaseBank(string songId)
    {
        if (!loadedBanks.TryGetValue(songId, out var bank)) return;
        bank.Dispose();
        loadedBanks.Remove(songId);
    }

    private int Position()
    {
        foreach (Stem stem in stems)
            if (stem.playingId != 0 && AkUnitySoundEngine.GetSourcePlayPosition(stem.playingId, out int ms) == AKRESULT.AK_Success)
                return ms;
        return -1;
    }

    private uint Post(Stem stem, string songId)
    {
        string evt = EventFor(stem, songId);
        if (evt == null) return 0;
        return AkUnitySoundEngine.PostEvent(evt, stem.emitter,
            (uint)AkCallbackType.AK_EndOfEvent,
            OnStemEnded, null);
    }

    // The caller owns any nonzero ID, including a post whose seek failed.
    private bool TryPostAt(Stem stem, string songId, int position, out uint id)
    {
        var info = songLibrary.FindById(songId);
        id = Post(stem, songId);
        if (info == null || id == 0 || position < 0 || position >= info.durationMs) return false;
        if (position > 0 && AkUnitySoundEngine.SeekOnEvent(EventFor(stem, songId),
                stem.emitter, position, false, id) != AKRESULT.AK_Success) return false;
        if (paused) AkUnitySoundEngine.ExecuteActionOnPlayingID(AkActionOnEventType.AkActionOnEventType_Pause, id);
        return true;
    }

    private static void StopStems(IEnumerable<Stem> tracks)
    {
        foreach (Stem track in tracks)
            if (track.playingId != 0) AkUnitySoundEngine.StopPlayingID(track.playingId);
    }

    private void PlayFromStart()
    {
        switchError = null;
        var next = (Stem[])stems.Clone();
        for (int i = 0; i < stems.Length; i++)
        {
            string songId = stems[i].song;
            if (EventFor(stems[i], songId) == null) continue;
            if (!LoadSong(songId) || (next[i].playingId = Post(stems[i], songId)) == 0)
            {
                StopStems(next);
                switchError = switchError ?? $"无法播放{stems[i].label}";
                return;
            }
        }
        stems = next;
        paused = false;
        ApplyMix();
    }

    private void EnableStageAudio(string bankFolder)
    {
        roomPreset = 1; // StemHall remains available when the optional bank is absent.
        stageWarning = null;
        if (DynamicHall) return;
        if (string.IsNullOrEmpty(bankFolder) || !File.Exists(Path.Combine(bankFolder, "AureliaAcoustics.bnk")))
        {
            stageWarning = "未安装 AureliaAcoustics.bnk，已使用音乐厅混响";
            return;
        }
        if (!SetAcoustics(true))
        {
            stageWarning = "已使用音乐厅混响 · " + switchError;
            Debug.LogWarning(stageWarning, this);
        }
    }

    private static void FollowModel(ref Stem stem)
    {
        if (!stem.anchor) return;
        var node = stem.emitter.transform;
        var position = stem.anchor.transform.position;
        if (node.position == position) return;
        node.position = position;
        // AkGameObj.Update may already have run this frame. Set the position before posting audio.
        AkUnitySoundEngine.SetObjectPosition(stem.emitter, position, node.forward, node.up);
    }

    private void BindSource(ref Stem stem, bool follow)
    {
        stem.anchor = null;
        if (follow && stage.TryGetValue(stem.eventName, out var origin) && origin)
        {
            stem.anchor = origin;
            FollowModel(ref stem);
        }
        var sound = stem.emitter.GetComponent<AkGameObj>();
        if (sound) sound.ScalingFactor = stem.profile.range;
    }

    private void RestoreStage()
    {
        if (!InstallLayout(BuildDefaultLayout(layoutSong), layoutSong, false)) return;
        venuePreset = 0;
        if (!InConcertHall) return;
        bypassReflections = false;
        EnableStageAudio(AkBasePathGetter.Get().SoundBankBasePath);
        ApplyMix();
    }

    private SpatialLayout BuildDefaultLayout(string songId)
    {
        SongRecord info = songLibrary != null ? songLibrary.FindById(songId) : null;
        var entries = new List<SpatialLayout.Entry>(defaultLayout.objects.Length);
        for (int i = 0; i < defaultLayout.objects.Length; i++)
        {
            var def = defaultLayout.objects[i];
            string role = SongRecord.RoleFromEvent(def.track);
            if (info != null && !info.HasRole(role)) continue;
            entries.Add(new SpatialLayout.Entry
            {
                track = def.track,
                sourceSong = songId,
                position = def.position,
                followStage = def.followStage,
                muted = info != null && info.DefaultMute(role)
            });
        }
        return new SpatialLayout { version = 2, song = songId, objects = entries.ToArray(),
            reflectionProfile = DynamicHall ? 1 : 0, bypassReflections = DynamicHall && bypassReflections };
    }

    private void SwitchSong(int target, string songId)
    {
        switchError = null;
        var info = songLibrary != null ? songLibrary.FindById(songId) : null;
        if (info == null)
        {
            switchError = $"曲库中未找到曲目：{songId}";
            return;
        }
        if (target == WholeSong)
        {
            SpatialLayout layout = hallPreset ? MakeHallLayout(songId) : BuildDefaultLayout(songId);
            if (InstallLayout(layout, songId, false, false))
            {
                layoutSong = songId;
                UpdateLayoutPath();
                if (!hallPreset && venuePreset != 0) ApplyVenuePreset(venuePreset);
            }
            return;
        }
        if (!LoadSong(songId)) return;
        bool active = IsPlaying;
        int position = active ? Position() : 0;
        uint next = 0;
        if (position < 0 || position >= info.durationMs)
            switchError = "无法在当前播放位置接入这条分轨。";
        else if (active && EventFor(stems[target], songId) != null &&
                 !TryPostAt(stems[target], songId, position, out next))
            switchError = $"无法切换{stems[target].label}。";

        if (switchError == null)
        {
            if (stems[target].playingId != 0) AkUnitySoundEngine.StopPlayingID(stems[target].playingId);
            stems[target].playingId = next;
            stems[target].song = songId;
            ApplyMix();
        }
        else if (next != 0) AkUnitySoundEngine.StopPlayingID(next);
        ReleaseUnusedBanks();
    }

    private void OnStemEnded(object cookie, AkCallbackType type, AkCallbackInfo info)
    {
        if (!(info is AkEventCallbackInfo ended) || catalog == null) return;
        int index = Array.FindIndex(stems, stem => stem.playingId == ended.playingID);
        if (index >= 0) stems[index].playingId = 0;
    }

    private void SetPaused(bool pause)
    {
        var action = pause ? AkActionOnEventType.AkActionOnEventType_Pause
                           : AkActionOnEventType.AkActionOnEventType_Resume;
        foreach (Stem stem in stems)
            if (stem.playingId != 0) AkUnitySoundEngine.ExecuteActionOnPlayingID(action, stem.playingId);
        paused = pause;
    }

    private void ApplyMix()
    {
        if (catalog == null || Camera.main == null) return;
        var listener = Camera.main.gameObject;
        bool anySolo = Array.Exists(stems, stem => stem.solo && EventFor(stem, stem.song) != null);
        using (var send = new AkAuxSendArray())
        for (int i = 0; i < stems.Length; i++)
        {
            var stem = stems[i];
            stems[i].wetGain = 0;
            bool audible = !stem.muted && (!anySolo || stem.solo);
            float gain = audible ? Mathf.Pow(10f, stem.decibels / 20f) : 0f;
            stems[i].dryGain = gain;
            UpdateDirect(ref stems[i], listener, true);
            if (!loadedBanks.ContainsKey(stem.song) || EventFor(stem, stem.song) == null) continue;
            var eq = bypassEffects || stem.bypassEq ? Vector3.zero : stem.eqDb;
            for (int band = 0; band < StemEffects.EqBands.Length; band++)
                SetBand(stem.emitter, StemEffects.EqBands[band].Parameter, eq[band]);
            send.Reset();
            stems[i].wetGain = bypassEffects || bypassRoom ? 0 : gain * stem.roomSend;
            if (DynamicHall) continue;
            if (hallPreset)
            {
                var hallResult = SetHallSends(stem.emitter,
                    !bypassEffects && !bypassRoom ? gain * stem.roomSend : 0f);
                if (hallResult != AKRESULT.AK_Success)
                    Debug.LogWarning($"Could not set hall sends: {hallResult}", this);
                continue;
            }
            if (!bypassEffects && !bypassRoom && gain * stem.roomSend > 0f)
                send.Add(listener, AkUnitySoundEngine.GetIDFromString(StemEffects.RoomBuses[roomPreset]),
                    gain * stem.roomSend);
            var sendResult = send.SetValues(stem.emitter);
            if (sendResult != AKRESULT.AK_Success)
                Debug.LogWarning($"Could not set {stem.label} reverb send: {sendResult}", this);
        }
        UpdateAcoustics(true);
    }

    private void UpdateDirect(ref Stem stem, GameObject listener, bool force)
    {
        float gain = stem.dryGain * stem.profile.Radiation(stem.Axis,
            listener.transform.position - stem.emitter.transform.position);
        if (!force && Mathf.Abs(stem.appliedGain - gain) < .00001f) return;
        var result = AkUnitySoundEngine.SetGameObjectOutputBusVolume(stem.emitter, listener, gain);
        if (result == AKRESULT.AK_Success) stem.appliedGain = gain;
        else Debug.LogWarning($"Could not set {stem.eventName} gain: {result}", this);
    }

    private void LateUpdate()
    {
        if (catalog == null) return;
        var main = Camera.main;
        if (!main) return;
        var listener = main.gameObject;
        for (int i = 0; i < stems.Length; i++)
        {
            FollowModel(ref stems[i]);
            UpdateDirect(ref stems[i], listener, false);
        }
        if (DynamicHall && !paused && !bypassEffects && !bypassRoom) UpdateAcoustics(false);
    }

    private void UpdateAcoustics(bool force)
    {
        if (!DynamicHall) return;
        try
        {
            if (!acoustics.BeginUpdate(force, out bool moved)) return;
            for (int i = 0; i < stems.Length; i++)
                acoustics.Route(i, stems[i].emitter, stems[i].wetGain, bypassReflections, moved,
                    stems[i].profile, stems[i].Axis);
        }
        catch (Exception ex)
        {
            SetAcoustics(false);
            switchError = "动态声场已回退到原路由 · " + ex.Message;
            ApplyMix();
        }
    }

    private bool SetAcoustics(bool active)
    {
        if (DynamicHall == active) return true;
        if (!active)
        {
            acoustics.Dispose();
            acoustics = null;
            return true;
        }
        try
        {
            if (!Camera.main || !InConcertHall)
                throw new InvalidOperationException("场景中缺少音乐厅或监听器");
            acoustics = new AureliaRenderer(Camera.main, transform);
            stageWarning = null;
            switchError = null;
            return true;
        }
        catch (Exception ex)
        {
            switchError = ex.Message;
            return false;
        }
    }

    private void SetBand(GameObject emitter, string parameter, float db)
    {
        var result = AkUnitySoundEngine.SetRTPCValue(parameter, db, emitter, 30);
        if (result != AKRESULT.AK_Success) Debug.LogWarning($"{parameter}: {result}", this);
    }

    private Stem[] catalog;
    private SpatialLayout defaultLayout;
    private string layoutSong;

    private static bool InRange(float value, float min, float max) => value >= min && value <= max;

    private void ApplyVenuePreset(int preset)
    {
        if (stems == null) return;
        bool concert = preset == 2;
        var placedTracks = new HashSet<string>();
        for (int i = 0; i < stems.Length; i++)
        {
            string track = stems[i].eventName;
            if (EventFor(stems[i], stems[i].song) == null || !placedTracks.Add(track)) continue;

            // The initial seat is (0, 1, -10), facing +Z. These are fixed world positions.
            if (track == "Play_Stem_Vocal")
                PlaceVenueStem(i, new Vector3(0f, 1.40f, -6.50f), concert ? 0.07f : 0.18f);
            else if (track == "Play_Stem_Harmony")
                PlaceVenueStem(i, concert ? new Vector3(1.35f, 1.85f, -6.45f) : new Vector3(0.90f, 1.45f, -6.05f),
                    concert ? 0.14f : 0.27f);
            else if (track == "Play_Stem_Bass")
                PlaceVenueStem(i, concert ? new Vector3(-0.40f, 0.70f, -6.85f) : new Vector3(-0.85f, 1.0f, -5.75f),
                    concert ? 0.04f : 0.08f);
            else if (track == "Play_Stem_Drums")
                PlaceVenueStem(i, concert ? new Vector3(0.45f, 1.65f, -5.15f) : new Vector3(0.15f, 1.30f, -5.30f),
                    concert ? 0.10f : 0.17f);
            else if (track == "Play_Stem_Guitar")
                PlaceVenueStem(i, concert ? new Vector3(2.65f, 2.75f, -6.65f) : new Vector3(1.65f, 1.18f, -6.25f),
                    concert ? 0.11f : 0.20f);
            else if (track == "Play_Stem_Piano")
                PlaceVenueStem(i, concert ? new Vector3(-2.65f, 2.75f, -6.65f) : new Vector3(-1.80f, 1.15f, -6.25f),
                    concert ? 0.11f : 0.21f);
            else if (track == "Play_Stem_Other")
                PlaceVenueStem(i, concert ? new Vector3(-3.65f, 2.20f, -7.05f) : new Vector3(-1.60f, 1.35f, -5.45f),
                    concert ? 0.16f : 0.30f);
            else if (track == "Play_Stem_Instrumental")
                PlaceVenueStem(i, concert ? new Vector3(3.65f, 2.20f, -7.05f) : new Vector3(1.55f, 1.35f, -5.40f),
                    concert ? 0.16f : 0.28f);
        }
        SetHallActive(false);
        venuePreset = preset;
        roomPreset = 1;
        ApplyMix();
        switchError = concert ? "已应用演唱会布局" : "已应用音乐厅布局";
    }

    private void PlaceVenueStem(int index, Vector3 position, float send)
    {
        stems[index].anchor = null;
        stems[index].emitter.transform.position = position;
        stems[index].roomSend = send;
    }

    private SpatialLayout CaptureLayout()
    {
        return new SpatialLayout
        {
            version = 2,
            song = layoutSong,
            hallPreset = hallPreset,
            hasMix = true,
            roomPreset = roomPreset,
            bypassEffects = bypassEffects,
            bypassRoom = bypassRoom,
            reflectionProfile = DynamicHall ? 1 : 0,
            bypassReflections = DynamicHall && bypassReflections,
            objects = Array.ConvertAll(stems, s => new SpatialLayout.Entry
            {
                track = s.eventName,
                sourceSong = s.song,
                position = s.emitter.transform.position,
                followStage = s.anchor != null,
                muted = s.muted,
                decibels = s.decibels,
                solo = s.solo,
                eqDb = s.eqDb,
                bypassEq = s.bypassEq,
                roomSend = s.roomSend,
            })
        };
    }

    private Stem[] ResolveLayout(SpatialLayout layout, string songId, bool sync)
    {
        if (layout == null || (layout.version != 1 && layout.version != 2) ||
            !string.Equals(layout.song, songId, StringComparison.Ordinal) || layout.objects == null)
            throw new InvalidDataException("布局版本或所属曲目不匹配。");
        bool applyMix = layout.version == 2 && layout.HasMixSettings();
        if (layout.version == 2 && (layout.reflectionProfile < 0 || layout.reflectionProfile > 1))
            throw new InvalidDataException("未知的反射模式。");
        if (applyMix && (layout.roomPreset < 0 || layout.roomPreset >= StemEffects.RoomBuses.Length))
            throw new InvalidDataException("预设的混响类型无效。");
        var resolved = new Stem[layout.objects.Length];
        for (int i = 0; i < resolved.Length; i++)
        {
            var entry = layout.objects[i];
            int t = entry == null ? -1 : Array.FindIndex(catalog, s => s.eventName == entry.track);
            var sourceRecord = entry != null && songLibrary != null ? songLibrary.FindById(entry.sourceSong) : null;
            if (t < 0 || sourceRecord == null
                || float.IsNaN(entry.position.sqrMagnitude) || float.IsInfinity(entry.position.sqrMagnitude))
                throw new InvalidDataException("布局含有无效的音轨或坐标。");
            if (applyMix &&
                (!InRange(entry.decibels, -60f, 0f) || !InRange(entry.roomSend, 0f, 1f) ||
                 !InRange(entry.eqDb.x, StemEffects.MinDb, StemEffects.MaxDb) ||
                 !InRange(entry.eqDb.y, StemEffects.MinDb, StemEffects.MaxDb) ||
                 !InRange(entry.eqDb.z, StemEffects.MinDb, StemEffects.MaxDb)))
                throw new InvalidDataException($"预设第 {i + 1} 个音源的混音参数超出范围。");
            Stem stem = catalog[t];
            if (!sync)
            {
                int previous = Array.FindIndex(stems, s => s.eventName == entry.track);
                if (previous >= 0) stem = stems[previous];
            }
            stem.emitter = catalog[t].emitter;
            stem.song = sourceRecord.id;
            stem.playingId = 0;
            if (layout.version == 2)
            {
                stem.muted = entry.muted;
                if (applyMix)
                {
                    stem.decibels = entry.decibels;
                    stem.solo = entry.solo;
                    stem.eqDb = entry.eqDb;
                    stem.bypassEq = entry.bypassEq;
                    stem.roomSend = entry.roomSend;
                }
            }
            resolved[i] = stem;
        }
        return resolved;
    }

    private bool InstallLayout(SpatialLayout layout, string songId, bool append, bool sync = true)
    {
        Stem[] created = null;
        bool hadHall = hallReturns != null;
        bool hadAcoustics = DynamicHall;
        try
        {
            Stem[] resolved = ResolveLayout(layout, songId, sync);
            created = new Stem[resolved.Length];
            if (!append && layout.version == 2 && layout.hallPreset && !PrepareHall())
                throw new IOException(switchError);
            if (!append && layout.version == 2 && layout.reflectionProfile == 1 && !SetAcoustics(true))
                throw new IOException(switchError);
            bool active = IsPlaying;
            int ms = active && sync ? Position() : 0;
            for (int i = 0; i < resolved.Length; i++)
            {
                Stem stem = resolved[i];
                string source = stem.song;
                string evt = EventFor(stem, source);
                if (evt != null && !LoadSong(source)) throw new IOException(switchError);
                stem.emitter = Instantiate(stem.emitter, layout.objects[i].position, stem.emitter.transform.rotation, transform);
                created[i] = stem;
                stem.emitter.SetActive(true);
                BindSource(ref stem, layout.version == 2 && layout.objects[i].followStage);
                created[i] = stem;
                if (active && evt != null && !TryPostAt(stem, source, ms, out created[i].playingId))
                    throw new IOException("无法将音源同步到当前播放位置。");
            }
        }
        catch (Exception ex)
        {
            if (created != null)
            {
                StopStems(created);
                foreach (var stem in created) if (stem.emitter != null) Destroy(stem.emitter);
            }
            if (!hadHall && hallReturns != null) DisposeHall();
            if (!hadAcoustics && DynamicHall) SetAcoustics(false);
            switchError = ex.Message;
            ReleaseUnusedBanks();
            return false;
        }
        if (append)
        {
            int previousCount = stems.Length;
            Array.Resize(ref stems, previousCount + created.Length);
            Array.Copy(created, 0, stems, previousCount, created.Length);
        }
        else
        {
            StopStems(stems);
            foreach (var s in stems) Retire(s);
            stems = created;
        }
        if (!append)
        {
            bool useHall = layout.version == 2 && layout.hallPreset;
            SetHallActive(useHall);
            if (layout.version != 2 || layout.reflectionProfile == 0) SetAcoustics(false);
            bypassReflections = DynamicHall && layout.bypassReflections;
            if (useHall) venuePreset = 0;
            if (layout.version == 2 && layout.HasMixSettings())
            {
                roomPreset = layout.roomPreset;
                bypassEffects = layout.bypassEffects;
                bypassRoom = layout.bypassRoom;
            }
        }
        selected = append ? stems.Length - 1 : 0;
        RefreshObjects();
        return true;
    }

    private void ReleaseUnusedBanks()
    {
        foreach (string bank in new List<string>(loadedBanks.Keys))
            if (!Array.Exists(stems, s => string.Equals(s.song, bank, StringComparison.Ordinal))) ReleaseBank(bank);
    }

    private void Retire(Stem stem)
    {
        stem.emitter.SetActive(false);
        if (!Array.Exists(catalog, s => s.emitter == stem.emitter)) Destroy(stem.emitter);
    }

    private void RefreshObjects()
    {
        sourceMap.Refresh(stems);
        effectsRow = -1;
        picker = PickerClosed;
        switchError = null;
        ReleaseUnusedBanks();
        ApplyMix();
    }

    private void RemoveTrack(int index)
    {
        if (stems[index].playingId != 0) AkUnitySoundEngine.StopPlayingID(stems[index].playingId);
        Retire(stems[index]);
        var objects = new List<Stem>(stems);
        objects.RemoveAt(index);
        stems = objects.ToArray();
        selected = Mathf.Max(0, index - 1);
        RefreshObjects();
    }

    private void OnDestroy()
    {
        acoustics?.Dispose();
        DisposeImportService();
        DisposeHall();
        bool initialized = AkUnitySoundEngine.IsInitialized();
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
        outputSelector.Dispose();
#endif
        if (initialized && catalog != null) StopStems(stems);
        foreach (string song in new List<string>(loadedBanks.Keys)) ReleaseBank(song);
    }
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
    private void PauseForSpeakerCheck()
    {
        if (IsPlaying && !paused) SetPaused(true);
    }
#endif
}
