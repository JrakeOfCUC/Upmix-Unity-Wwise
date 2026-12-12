using System;
using UnityEngine;

public sealed partial class SpatialStemPlayer
{
    private readonly SourceMap sourceMap = new SourceMap();
    public bool MixerOpen { get; set; }
    public bool ClearView { get; private set; }

    public void SetClearView(bool clear)
    {
        if (ClearView == clear) return;
        ClearView = clear;
        foreach (var stem in stems)
        {
            if (!stem.emitter) continue;
            var label = stem.emitter.GetComponentInChildren<SpatialStemLabel>(true);
            if (!label) continue;
            label.enabled = !clear;
            if (label.TryGetComponent(out MeshRenderer marker)) marker.forceRenderingOff = clear;
        }
    }

    private Vector2 mixerScroll;
    private const int PickerClosed = -2;
    private int picker = PickerClosed;
    private int effectsRow = -1;
    private int sourceTrack, selected;
    private Vector2 editorScroll;
    private string layoutPath;

    private void UpdateLayoutPath()
    {
        layoutPath = SpatialLayout.DefaultPath(Application.persistentDataPath, layoutSong);
    }

    private static float InterfaceScale()
    {
        return Mathf.Clamp(Mathf.Min(Screen.width / 1060f, Screen.height / 710f), 0.65f, 2.5f);
    }

    private static float EffectSlider(string label, float value, float min, float max, bool percent = false)
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label(label, GUILayout.Width(128));
        float next = GUILayout.HorizontalSlider(value, min, max);
        GUILayout.Label(percent ? $"{next:P0}" : $"{next:+0.0;-0.0;0.0} dB", GUILayout.Width(65));
        GUILayout.EndHorizontal();
        return next;
    }

    private bool DrawVenuePresetButtons()
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label("场地预设", GUILayout.Width(70));
        bool model = InConcertHall && stems.Length > 0 && System.Array.TrueForAll(stems, s => s.anchor != null);
        bool stageLayout = InConcertHall && GUILayout.Button(model ? "模型舞台（已选）" : "模型舞台");
        bool hall = GUILayout.Button(!hallPreset && venuePreset == 1 ? "音乐厅（已选）" : "音乐厅");
        bool concert = GUILayout.Button(!hallPreset && venuePreset == 2 ? "演唱会（已选）" : "演唱会");
        bool hallB = GUILayout.Button(hallPreset ? "音乐厅 B（已选）" : "音乐厅 B");
        GUILayout.EndHorizontal();
        if (stageLayout) { RestoreStage(); return true; }
        if (hall) { ApplyVenuePreset(1); return true; }
        if (concert) { ApplyVenuePreset(2); return true; }
        if (hallB)
        {
            InstallLayout(MakeHallLayout(layoutSong), layoutSong, false);
            return true;
        }
        return false;
    }

    private Vector2 pickerScroll;

    private void OnGUI()
    {
        if (editMode == PlaybackMode && !MixerOpen)
        {
            if (!ClearView) sourceMap.Draw(stems, minimapRadius, hallPreset && !DynamicHall, InConcertHall);
            return;
        }

        Matrix4x4 matrix = GUI.matrix;
        int depth = GUI.depth;
        float scale = InterfaceScale();
        GUI.matrix = matrix * Matrix4x4.Scale(new Vector3(scale, scale, 1f));
        try
        {
            if (editMode != PlaybackMode)
            {
                GUI.depth = -100;
                DrawEditor();
            }
            else if (importOpen)
            {
                GUI.depth = -100;
                DrawImportPanel();
            }
            else DrawPlaybackMenu();
        }
        finally
        {
            GUI.matrix = matrix;
            GUI.depth = depth;
        }
    }

    private void DrawPlaybackMenu()
    {
        int previousDepth = GUI.depth;
        GUI.depth = -100;
        var previousColor = GUI.color;
        GUI.color = new Color(0.06f, 0.08f, 0.11f, 0.85f);
        float scale = InterfaceScale();
        float screenWidth = Screen.width / scale;
        float screenHeight = Screen.height / scale;
        GUI.DrawTexture(new Rect(0, 0, screenWidth, screenHeight), Texture2D.whiteTexture);
        GUI.color = previousColor;

        float width = Mathf.Min(820f, screenWidth - 20f);
        float height = Mathf.Min(640f, screenHeight - 20f);
        var area = new Rect((screenWidth - width) / 2f, (screenHeight - height) / 2f, width, height);
        GUILayout.BeginArea(area, GUI.skin.window);
        GUILayout.Label("分轨混音    ·    Esc 返回场景");
        bool active = IsPlaying;
        bool wasEnabled = GUI.enabled;
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
        wasEnabled &= outputSelector.Draw(PauseForSpeakerCheck);
#endif
        GUILayout.BeginHorizontal();
        GUI.enabled = wasEnabled && catalog != null && (!active || paused);
        if (GUILayout.Button("播放"))
        {
            if (active) SetPaused(false);
            else PlayFromStart();
        }
        GUI.enabled = wasEnabled && active && !paused;
        if (GUILayout.Button("暂停")) SetPaused(true);
        GUI.enabled = wasEnabled;
        GUILayout.EndHorizontal();
        GUI.enabled = wasEnabled && catalog != null;
        DrawVenuePresetButtons();
        if (GUILayout.Button("空间音源编辑 · " + SongTitle(layoutSong), GUILayout.Height(28f)))
        {
            EnterEditor();
            GUIUtility.ExitGUI();
        }
        GUI.enabled = wasEnabled;
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("整首换歌")) picker = WholeSong;
        if (GUILayout.Button("导入新歌", GUILayout.Width(140f)))
        {
            OpenImportPanel();
            GUIUtility.ExitGUI();
        }
        GUILayout.EndHorizontal();
        if (picker != PickerClosed && songLibrary != null)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(picker == WholeSong ? "选择整首歌曲" : "选择分轨 · " + stems[picker].label);
            if (GUILayout.Button("＋ 导入新歌", GUILayout.Width(110f)))
            {
                picker = PickerClosed;
                OpenImportPanel();
                GUIUtility.ExitGUI();
            }
            GUILayout.EndHorizontal();
            int position = active && picker != WholeSong ? Position() : 0;
            var list = songLibrary.AllSongs;
            float pickerHeight = Mathf.Min(190f, ((list.Count + 1) / 2) * 28f + 12f);
            pickerScroll = GUILayout.BeginScrollView(pickerScroll, GUILayout.Height(pickerHeight));
            for (int j = 0; j < list.Count; j++)
            {
                if (j % 2 == 0) GUILayout.BeginHorizontal();
                SongRecord song = list[j];
                bool enabled = wasEnabled && (picker == WholeSong ||
                    (picker >= 0 && EventFor(stems[picker], song.id) != null &&
                     position >= 0 && position < song.durationMs && stems[picker].song != song.id));
                GUI.enabled = enabled;
                string label = song.isUserSong ? $"{song.title} [用户]" : song.title;
                if (GUILayout.Button(label))
                {
                    SwitchSong(picker, song.id);
                    picker = PickerClosed;
                }
                if (j % 2 == 1 || j == list.Count - 1) GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
            GUI.enabled = wasEnabled;
            if (GUILayout.Button("关闭选曲")) picker = PickerClosed;
        }
        if (switchError != null) GUILayout.Label(switchError);
        if (stageWarning != null && !hallPreset && roomPreset == 1) GUILayout.Label(stageWarning);
        mixerScroll = GUILayout.BeginScrollView(mixerScroll);
        GUILayout.BeginHorizontal();
        bool bypass = GUILayout.Toggle(bypassEffects, "旁通全部效果", GUI.skin.button);
        bool roomOff = GUILayout.Toggle(bypassRoom, "旁通混响", GUI.skin.button);
        GUI.enabled = wasEnabled && !hallPreset && !DynamicHall;
        int preset = GUILayout.Toolbar(roomPreset, StemEffects.RoomLabels);
        GUI.enabled = wasEnabled;
        GUILayout.EndHorizontal();
        if (hallPreset && !DynamicHall) GUILayout.Label("音乐厅 B · 2 路早反射 + 6 路空间混响");
        bool changed = bypass != bypassEffects || roomOff != bypassRoom || preset != roomPreset;
        GUILayout.BeginHorizontal();
        bool useGeometry = GUILayout.Toggle(DynamicHall, "Aurelia 动态声场", GUI.skin.button);
        if (useGeometry != DynamicHall && SetAcoustics(useGeometry)) changed = true;
        if (DynamicHall)
        {
            bool earlyOff = GUILayout.Toggle(bypassReflections, "旁通早反射", GUI.skin.button);
            changed |= earlyOff != bypassReflections;
            bypassReflections = earlyOff;
            GUILayout.Label(stems.Length > AureliaRenderer.MaxSources ? "前 12 轨反射 · 全轨混响" : "几何反射 · 1.65 秒混响");
        }
        GUILayout.EndHorizontal();
        bypassEffects = bypass;
        bypassRoom = roomOff;
        roomPreset = preset;
        for (int i = 0; i < stems.Length; i++)
        {
            var stem = stems[i];
            GUILayout.BeginHorizontal(GUILayout.Height(32f));
            GUILayout.Label(stem.label, GUILayout.Width(64f));
            if (GUILayout.Button(SongTitle(stem.song), GUILayout.Width(130f))) picker = i;
            if (EventFor(stem, stem.song) == null)
            {
                GUILayout.Label("本曲无此分轨");
                GUILayout.EndHorizontal();
                continue;
            }
            float db = GUILayout.HorizontalSlider(stem.decibels, -60f, 0f, GUILayout.MinWidth(48f));
            GUILayout.Label($"{db:0.0} dB", GUILayout.Width(62f));
            bool mute = GUILayout.Toggle(stem.muted, "Mute", GUI.skin.button, GUILayout.Width(50f));
            bool solo = GUILayout.Toggle(stem.solo, "Solo", GUI.skin.button, GUILayout.Width(50f));
            if (GUILayout.Button("效果", GUILayout.Width(48))) effectsRow = effectsRow == i ? -1 : i;
            GUILayout.EndHorizontal();
            if (effectsRow == i)
            {
                var send = EffectSlider("混响发送量", stem.roomSend, 0, 1, true);
                bool eqOff = GUILayout.Toggle(stem.bypassEq, "旁通此轨 EQ");
                Vector3 eq = stem.eqDb;
                for (int band = 0; band < StemEffects.EqBands.Length; band++)
                    eq[band] = EffectSlider(StemEffects.EqBands[band].Label, eq[band],
                        StemEffects.MinDb, StemEffects.MaxDb);
                if (GUILayout.Button("均衡器归零")) eq = Vector3.zero;
                changed |= eq != stem.eqDb || eqOff != stem.bypassEq || send != stem.roomSend;
                stems[i].roomSend = send;
                stems[i].bypassEq = eqOff;
                stems[i].eqDb = eq;
            }
            if (db == stem.decibels && mute == stem.muted && solo == stem.solo) continue;
            stems[i].decibels = db;
            stems[i].muted = mute;
            stems[i].solo = solo;
            changed = true;
        }
        GUILayout.EndScrollView();
        GUILayout.EndArea();
        GUI.depth = previousDepth;
        if (changed) ApplyMix();
    }

    private void DrawHallPresetControls()
    {
        GUILayout.Label("位置预设（替换当前对象，可恢复初始布局）");
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("应用音乐厅 B"))
        {
            InstallLayout(MakeHallLayout(layoutSong), layoutSong, false);
            GUIUtility.ExitGUI();
        }
        if (GUILayout.Button("恢复初始布局"))
        {
            RestoreStage();
            GUIUtility.ExitGUI();
        }
        GUILayout.EndHorizontal();
        if (DynamicHall) GUILayout.Label("当前：Aurelia 动态声场 · 反射随音源与听音位移动");
        else if (hallPreset) GUILayout.Label("音乐厅 B · 2 路早反射 + 6 路空间混响");
        else GUILayout.Label("当前：普通布局");
    }
}
