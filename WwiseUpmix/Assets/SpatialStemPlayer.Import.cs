using System;
using System.IO;
using UnityEngine;

public sealed partial class SpatialStemPlayer
{
    private const int ImportTabStems = 0;
    private const int ImportTabStereo = 1;
    private const int ImportTabPackage = 2;
    private const int ImportTabTools = 3;

    private static readonly string[] ImportTabLabels =
        { "导入分轨文件夹", "从立体声原曲导入", "导入歌曲包", "工具配置" };
    private static readonly string[] SeparationWorkflowIds = { "six_stems", "vocals", "dry_vocals" };
    private static readonly string[] SeparationWorkflowLabels = { "六轨分离（推荐）", "人声／伴奏两轨", "提取主唱干声（含和声）" };
    private static readonly string[] SeparationDeviceIds = { "auto", "cpu" };
    private static readonly string[] SeparationDeviceLabels = { "自动（优先 GPU）", "仅 CPU" };

    private bool importOpen;
    private int importTab;
    private ImportSettings importSettings;
    private SongImportService importService;
    private string stemFolderInput = "";
    private StemScanResult stemScan;
    private string importSongTitle = "";
    private bool muteInstrumentalOverlap = true;
    private string stereoFileInput = "";
    private string packagePathInput = "";
    private string packageTitleOverride = "";
    private string importNotice;
    private Vector2 importScroll;
    private string lastHandledCompletedSongId;
    private string lastHandledSeparatedFolder;

    private void EnsureImportService()
    {
        if (songLibrary == null) InitializeSongLibrary();
        if (importSettings == null) importSettings = ImportSettings.LoadOrDetect(songLibrary.UserSongsRoot);
        if (importService == null) importService = new SongImportService(songLibrary);
    }

    private void OpenImportPanel()
    {
        EnsureImportService();
        importOpen = true;
        importNotice = null;
    }

    private void CloseImportPanel()
    {
        if (importService != null && importService.IsBusy) return;
        importOpen = false;
        importNotice = null;
    }

    private void DisposeImportService()
    {
        importService?.Dispose();
        importService = null;
    }

    private void UpdateImportService()
    {
        if (importService == null) return;
        importService.PollOnMainThread();
        var snap = importService.GetSnapshot();
        if (snap.State == ImportJobState.Completed && !string.IsNullOrEmpty(snap.CompletedSongId) &&
            !string.Equals(snap.CompletedSongId, lastHandledCompletedSongId, StringComparison.Ordinal))
        {
            lastHandledCompletedSongId = snap.CompletedSongId;
            string songId = snap.CompletedSongId;
            importOpen = false;
            SwitchSong(WholeSong, songId);
            if (!IsPlaying) PlayFromStart();
            switchError = $"已导入并切换至《{SongTitle(songId)}》";
            importService.ResetToIdle();
        }
        else if (snap.State == ImportJobState.SeparationCompleted && !string.IsNullOrEmpty(snap.SeparatedFolder) &&
                 !string.Equals(snap.SeparatedFolder, lastHandledSeparatedFolder, StringComparison.Ordinal))
        {
            lastHandledSeparatedFolder = snap.SeparatedFolder;
            stemFolderInput = snap.SeparatedFolder;
            ScanStemFolderIntoUi(snap.SeparatedFolder);
            importTab = ImportTabStems;
            importNotice = "音源分离已完成，请核对下方各分轨角色后点击“开始导入”。";
            importService.ResetToIdle();
        }
    }

    private void ScanStemFolderIntoUi(string folder)
    {
        importNotice = null;
        try
        {
            stemScan = StemRoleMatcher.ScanFolder(folder);
            importSongTitle = stemScan.SuggestedTitle;
            muteInstrumentalOverlap = stemScan.InstrumentalOverlap;
            if (stemScan.Candidates.Count == 0)
                importNotice = "所选目录中未找到 .wav 文件。";
        }
        catch (Exception ex)
        {
            stemScan = null;
            importNotice = "扫描失败：" + ex.Message;
        }
    }

    private void DrawImportPanel()
    {
        EnsureImportService();
        float scale = InterfaceScale();
        float screenWidth = Screen.width / scale;
        float screenHeight = Screen.height / scale;

        Color previousColor = GUI.color;
        GUI.color = new Color(0.05f, 0.07f, 0.10f, 0.90f);
        GUI.DrawTexture(new Rect(0, 0, screenWidth, screenHeight), Texture2D.whiteTexture);
        GUI.color = previousColor;

        float width = Mathf.Min(920f, screenWidth - 20f);
        float height = Mathf.Min(670f, screenHeight - 20f);
        var area = new Rect((screenWidth - width) / 2f, (screenHeight - height) / 2f, width, height);

        GUILayout.BeginArea(area, GUI.skin.window);
        var snap = importService.GetSnapshot();
        bool busy = importService.IsBusy;

        GUILayout.BeginHorizontal();
        GUILayout.Label("导入新歌   ·   Wwise 空间曲库");
        GUI.enabled = !busy;
        if (GUILayout.Button("返回混音界面", GUILayout.Width(120f)))
        {
            CloseImportPanel();
            GUIUtility.ExitGUI();
        }
        GUI.enabled = true;
        GUILayout.EndHorizontal();

        GUI.enabled = !busy;
        importTab = GUILayout.Toolbar(importTab, ImportTabLabels);
        GUI.enabled = true;

        if (busy || snap.State == ImportJobState.Failed || snap.State == ImportJobState.Cancelled)
        {
            DrawImportProgressBox(snap, busy);
        }

        importScroll = GUILayout.BeginScrollView(importScroll);
        if (!busy)
        {
            if (importTab == ImportTabStems) DrawImportStemsTab();
            else if (importTab == ImportTabStereo) DrawImportStereoTab();
            else if (importTab == ImportTabPackage) DrawImportPackageTab();
            else DrawImportToolsTab();
        }
        if (!string.IsNullOrEmpty(importNotice)) GUILayout.Label(importNotice);
        GUILayout.EndScrollView();
        GUILayout.EndArea();
    }

    private void DrawImportProgressBox(ImportSnapshot snap, bool busy)
    {
        GUILayout.BeginVertical(GUI.skin.box);
        GUILayout.Label($"当前阶段：{snap.Stage}   ({Mathf.RoundToInt(snap.Progress * 100f)}%)");
        Rect bar = GUILayoutUtility.GetRect(18f, 14f, GUILayout.ExpandWidth(true));
        DrawSolidRect(bar, new Color(0.16f, 0.20f, 0.26f, 1f));
        DrawSolidRect(new Rect(bar.x, bar.y, bar.width * Mathf.Clamp01(snap.Progress), bar.height),
            snap.State == ImportJobState.Failed ? new Color(0.78f, 0.24f, 0.24f, 1f) : new Color(0.18f, 0.65f, 0.72f, 1f));
        if (!string.IsNullOrEmpty(snap.LastLog)) GUILayout.Label("日志：" + snap.LastLog);
        if (!string.IsNullOrEmpty(snap.Error)) GUILayout.Label("错误：" + snap.Error);

        GUILayout.BeginHorizontal();
        if (busy)
        {
            if (GUILayout.Button("取消任务", GUILayout.Width(120f))) importService.Cancel();
        }
        else
        {
            if (importService.CanRetry && GUILayout.Button("重试", GUILayout.Width(100f))) importService.Retry();
            if (GUILayout.Button("关闭提示", GUILayout.Width(100f))) importService.ResetToIdle();
        }
        GUILayout.EndHorizontal();
        GUILayout.EndVertical();
    }

    private void DrawImportStemsTab()
    {
        GUILayout.Label("第 1 步：选择包含 WAV 分轨的文件夹（支持中文路径、部分分轨，支持 16/24 位 PCM 与 32 位浮点 WAV）");
        GUILayout.BeginHorizontal();
        stemFolderInput = GUILayout.TextField(stemFolderInput);
        if (GUILayout.Button("浏览…", GUILayout.Width(76f)))
        {
            string picked = NativeFilePicker.PickFolder("选择分轨 WAV 文件夹", stemFolderInput);
            if (!string.IsNullOrEmpty(picked))
            {
                stemFolderInput = picked;
                ScanStemFolderIntoUi(stemFolderInput);
            }
        }
        if (GUILayout.Button("扫描分轨", GUILayout.Width(90f)))
            ScanStemFolderIntoUi(stemFolderInput);
        GUILayout.EndHorizontal();

        if (!importSettings.HasWwiseBuildTools())
        {
            GUILayout.Label("提示：当前机器未配置 WwiseConsole 或 Ambisonics.wproj。请前往“工具配置”检查路径，或使用“导入歌曲包”直接加歌。");
        }

        if (stemScan == null) return;

        GUILayout.Space(6f);
        GUILayout.BeginHorizontal();
        GUILayout.Label("歌曲显示名（支持中文、空格和重名）：", GUILayout.Width(250f));
        importSongTitle = GUILayout.TextField(importSongTitle ?? string.Empty);
        GUILayout.EndHorizontal();

        GUILayout.Space(4f);
        GUILayout.Label($"第 2 步：核对文件与分轨角色（共扫描 {stemScan.Candidates.Count} 个 WAV，已选 {stemScan.SelectedValidCount} 条有效分轨）");

        bool changed = false;
        for (int i = 0; i < stemScan.Candidates.Count; i++)
        {
            var c = stemScan.Candidates[i];
            GUILayout.BeginHorizontal(GUI.skin.box);
            GUILayout.BeginVertical(GUILayout.Width(350f));
            GUILayout.Label(c.FileName);
            GUILayout.Label(c.Info.FormatSummary());
            GUILayout.EndVertical();

            if (!c.Info.Valid)
            {
                GUILayout.Label("文件损坏或不可读（已自动跳过）");
                GUILayout.EndHorizontal();
                continue;
            }

            GUILayout.Label("角色：" + StemRoleMatcher.LabelForRole(c.AssignedRole), GUILayout.Width(96f));
            if (GUILayout.Button("切换角色", GUILayout.Width(82f)))
            {
                c.AssignedRole = NextRole(c.AssignedRole);
                changed = true;
            }
            if (!string.IsNullOrEmpty(c.AssignedRole) && GUILayout.Button("跳过", GUILayout.Width(54f)))
            {
                c.AssignedRole = null;
                changed = true;
            }
            GUILayout.EndHorizontal();
        }
        if (changed)
        {
            stemScan.RecomputeValidation();
            muteInstrumentalOverlap = stemScan.InstrumentalOverlap;
        }

        if (stemScan.DuplicateRoles.Count > 0)
        {
            GUILayout.Label("⚠ 存在重复角色：" + string.Join("、", Array.ConvertAll(stemScan.DuplicateRoles.ToArray(), StemRoleMatcher.LabelForRole))
                + "。请为多余文件切换角色或点击“跳过”。");
        }
        if (!stemScan.Aligned)
        {
            GUILayout.Label($"⚠ 分轨时长存在差异（最大差值 {stemScan.DurationSpreadMs} ms，超过 {StemRoleMatcher.AlignmentToleranceMs} ms）。请确认各分轨起点已对齐。");
        }
        if (stemScan.InstrumentalOverlap)
        {
            GUILayout.BeginHorizontal(GUI.skin.box);
            muteInstrumentalOverlap = GUILayout.Toggle(muteInstrumentalOverlap,
                "同时选择了“伴奏”与乐器分轨：默认静音伴奏总轨，避免叠播");
            if (GUILayout.Button("跳过伴奏总轨", GUILayout.Width(110f)))
            {
                foreach (var c in stemScan.Candidates)
                    if (string.Equals(c.AssignedRole, "Instrumental", StringComparison.OrdinalIgnoreCase))
                        c.AssignedRole = null;
                stemScan.RecomputeValidation();
                muteInstrumentalOverlap = false;
            }
            GUILayout.EndHorizontal();
        }

        bool canBuild = stemScan.SelectedValidCount > 0 && stemScan.DuplicateRoles.Count == 0
            && !string.IsNullOrWhiteSpace(importSongTitle) && importSettings.HasWwiseBuildTools();
        GUI.enabled = canBuild;
        if (GUILayout.Button("开始导入并生成 Wwise 音库", GUILayout.Height(34f)))
        {
            importService.StartStemBuild(importSongTitle, stemScan.BuildRoleMap(), muteInstrumentalOverlap, importSettings);
        }
        GUI.enabled = true;
    }

    private void DrawImportStereoTab()
    {
        GUILayout.Label("从立体声原曲自动分离并导入（支持 WAV / FLAC / MP3 等格式）");
        bool hasCli = importSettings.HasSeparationCli();
        bool hasGui = importSettings.HasSeparationGui();

        if (hasCli)
        {
            GUILayout.Label("✓ 已检测到可编程音源分离引擎（AudioSeparation-Demo/runtime/python.exe + engine/worker.py）。");
            GUILayout.BeginHorizontal();
            stereoFileInput = GUILayout.TextField(stereoFileInput);
            if (GUILayout.Button("选择原曲…", GUILayout.Width(96f)))
            {
                string picked = NativeFilePicker.PickFile("选择立体声原曲", "音频文件",
                    new[] { "wav", "flac", "mp3", "m4a", "ogg" },
                    string.IsNullOrEmpty(stereoFileInput) ? null : Path.GetDirectoryName(stereoFileInput));
                if (!string.IsNullOrEmpty(picked)) stereoFileInput = picked;
            }
            GUILayout.EndHorizontal();

            int wfIdx = Mathf.Max(0, Array.IndexOf(SeparationWorkflowIds, importSettings.separationWorkflow));
            GUILayout.BeginHorizontal();
            GUILayout.Label("分离模式：", GUILayout.Width(80f));
            wfIdx = GUILayout.Toolbar(wfIdx, SeparationWorkflowLabels);
            importSettings.separationWorkflow = SeparationWorkflowIds[wfIdx];
            GUILayout.EndHorizontal();

            int devIdx = Mathf.Max(0, Array.IndexOf(SeparationDeviceIds, importSettings.separationDevice));
            GUILayout.BeginHorizontal();
            GUILayout.Label("运算设备：", GUILayout.Width(80f));
            devIdx = GUILayout.Toolbar(devIdx, SeparationDeviceLabels);
            importSettings.separationDevice = SeparationDeviceIds[devIdx];
            importSettings.separationFast = GUILayout.Toggle(importSettings.separationFast, "快速模式", GUILayout.Width(90f));
            GUILayout.EndHorizontal();

            GUI.enabled = !string.IsNullOrWhiteSpace(stereoFileInput) && File.Exists(stereoFileInput);
            if (GUILayout.Button("开始音源分离（完成后自动进入分轨确认）", GUILayout.Height(34f)))
            {
                importSettings.Save(songLibrary.UserSongsRoot);
                importService.StartStereoSeparation(stereoFileInput, importSettings);
            }
            GUI.enabled = true;
        }
        else
        {
            GUILayout.Label("未检测到内置 CLI 分离引擎。若本机已解压 AudioSeparation-Demo，请在“工具配置”指定目录。");
        }

        GUILayout.Space(12f);
        GUILayout.BeginVertical(GUI.skin.box);
        GUILayout.Label("独立图形界面分离衔接（备用 / 无 CLI 环境）：");
        string suggestedOut = Path.Combine(songLibrary.UserSongsRoot, "SeparationExports");
        GUILayout.Label("建议导出目录：" + suggestedOut);
        GUILayout.BeginHorizontal();
        GUI.enabled = hasGui;
        if (GUILayout.Button("打开独立分离工具"))
        {
            Directory.CreateDirectory(suggestedOut);
            importService.LaunchSeparationGui(importSettings, out importNotice);
        }
        GUI.enabled = true;
        if (GUILayout.Button("已分离完成，选择导出目录继续导入"))
        {
            string picked = NativeFilePicker.PickFolder("选择分离结果目录", suggestedOut);
            if (!string.IsNullOrEmpty(picked))
            {
                stemFolderInput = picked;
                ScanStemFolderIntoUi(picked);
                importTab = ImportTabStems;
            }
        }
        GUILayout.EndHorizontal();
        GUILayout.EndVertical();
    }

    private void DrawImportPackageTab()
    {
        GUILayout.Label("导入已生成的歌曲包（目录或 .zip，内含 song.json 与当前平台 .bnk，无需安装 Wwise）");
        GUILayout.BeginHorizontal();
        packagePathInput = GUILayout.TextField(packagePathInput);
        if (GUILayout.Button("选目录…", GUILayout.Width(76f)))
        {
            string picked = NativeFilePicker.PickFolder("选择歌曲包目录", packagePathInput);
            if (!string.IsNullOrEmpty(picked)) packagePathInput = picked;
        }
        if (GUILayout.Button("选 ZIP…", GUILayout.Width(76f)))
        {
            string picked = NativeFilePicker.PickFile("选择歌曲包 ZIP", "歌曲包", new[] { "zip" });
            if (!string.IsNullOrEmpty(picked)) packagePathInput = picked;
        }
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        GUILayout.Label("自定义显示名（可选，留空沿用包内名称）：", GUILayout.Width(280f));
        packageTitleOverride = GUILayout.TextField(packageTitleOverride ?? string.Empty);
        GUILayout.EndHorizontal();

        if (GUILayout.Button("导入歌曲包并立即播放", GUILayout.Height(34f)))
        {
            try
            {
                var record = importService.ImportSongPackage(packagePathInput, packageTitleOverride);
                importOpen = false;
                SwitchSong(WholeSong, record.id);
                if (!IsPlaying) PlayFromStart();
                switchError = $"已导入歌曲包并切换至《{record.title}》";
            }
            catch (Exception ex)
            {
                importNotice = "歌曲包导入失败：" + ex.Message;
            }
        }
    }

    private void DrawImportToolsTab()
    {
        GUILayout.Label("工具与模板路径配置（自动保存到持久化目录）：");
        importSettings.pythonPath = ToolPathField("Python 可执行文件", importSettings.pythonPath);
        importSettings.builderScriptPath = ToolPathField("build_user_song.py", importSettings.builderScriptPath);
        importSettings.wwiseProjectPath = ToolPathField("Ambisonics.wproj", importSettings.wwiseProjectPath);
        importSettings.wwiseConsolePath = ToolPathField("WwiseConsole", importSettings.wwiseConsolePath);
        importSettings.separationToolDir = ToolPathField("AudioSeparation-Demo 目录", importSettings.separationToolDir);

        GUILayout.Label($"用户曲库目录：{songLibrary.UserSongsRoot}");
        GUILayout.Label($"当前平台音库目录：{songLibrary.UserBankPlatformDir}");
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("重新自动检测"))
        {
            importSettings.FillDetectedDefaults();
            importNotice = "已重新检测本机工具路径。";
        }
        if (GUILayout.Button("保存配置"))
        {
            importSettings.Save(songLibrary.UserSongsRoot);
            importNotice = "工具配置已保存。";
        }
        GUILayout.EndHorizontal();
    }

    private static string ToolPathField(string label, string value)
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label(label, GUILayout.Width(190f));
        string next = GUILayout.TextField(value ?? string.Empty);
        GUILayout.EndHorizontal();
        return next;
    }

    private static string NextRole(string current)
    {
        if (string.IsNullOrEmpty(current)) return StemRoleMatcher.RoleIds[0];
        int idx = Array.IndexOf(StemRoleMatcher.RoleIds, current);
        if (idx < 0 || idx == StemRoleMatcher.RoleIds.Length - 1) return null;
        return StemRoleMatcher.RoleIds[idx + 1];
    }
}
