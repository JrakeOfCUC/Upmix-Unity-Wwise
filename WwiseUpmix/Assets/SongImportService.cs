using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

internal enum ImportJobState
{
    Idle,
    Separating,
    SeparationCompleted,
    BuildingBank,
    Completed,
    Failed,
    Cancelled
}

internal sealed class ImportSnapshot
{
    public ImportJobState State;
    public string Stage;
    public float Progress;
    public string LastLog;
    public string Error;
    public string CompletedSongId;
    public string SeparatedFolder;
}

internal sealed class SongImportService : IDisposable
{
    [Serializable]
    private sealed class StagePayload
    {
        public string stage;
        public string message;
        public float progress;
    }

    [Serializable]
    private sealed class PackageMetadata
    {
        public int schemaVersion;
        public string id;
        public string title;
        public int durationMs;
        public string bank;
        public string eventSuffix;
        public string[] roles;
        public bool muteInstrumentalByDefault;
        public string createdUtc;
    }

    private static readonly Regex PercentRegex = new Regex(@"(\d{1,3})%\|", RegexOptions.Compiled);
    private static readonly Regex WorkerStageRegex = new Regex(@"^@stage\s+\[(\d+),\s*(\d+),\s*""([^""]+)""\]", RegexOptions.Compiled);

    private readonly object sync = new object();
    private readonly SongLibrary library;
    private Process activeProcess;
    private bool cancelRequested;
    private bool processExited;
    private int exitCode;
    private string activeSongId;
    private string activeBankName;
    private string activeManifestPath;
    private string activeSeparationJobDir;
    private string resultJsonLine;
    private Action retryAction;

    private ImportJobState state = ImportJobState.Idle;
    private string stageText = "";
    private float progress;
    private string lastLog = "";
    private string errorMessage = "";
    private string completedSongId;
    private string separatedFolder;

    public SongImportService(SongLibrary library)
    {
        this.library = library;
    }

    public bool IsBusy
    {
        get
        {
            lock (sync) return state == ImportJobState.BuildingBank || state == ImportJobState.Separating;
        }
    }

    public bool CanRetry
    {
        get { lock (sync) return retryAction != null && (state == ImportJobState.Failed || state == ImportJobState.Cancelled); }
    }

    public ImportSnapshot GetSnapshot()
    {
        lock (sync)
        {
            return new ImportSnapshot
            {
                State = state,
                Stage = stageText,
                Progress = progress,
                LastLog = lastLog,
                Error = errorMessage,
                CompletedSongId = completedSongId,
                SeparatedFolder = separatedFolder
            };
        }
    }

    public void ResetToIdle()
    {
        if (IsBusy) Cancel();
        lock (sync)
        {
            state = ImportJobState.Idle;
            stageText = "";
            progress = 0f;
            lastLog = "";
            errorMessage = "";
            completedSongId = null;
            separatedFolder = null;
        }
    }

    public void StartStemBuild(string songTitle, Dictionary<string, string> roleToWav, bool muteInstrumentalByDefault, ImportSettings settings)
    {
        if (IsBusy) throw new InvalidOperationException("当前已有导入任务正在进行。");
        string cleanTitle = (songTitle ?? string.Empty).Trim();
        if (cleanTitle.Length == 0)
        {
            SetFailed("歌曲名不能为空。");
            return;
        }
        if (roleToWav == null || roleToWav.Count == 0)
        {
            SetFailed("请至少选择一条有效分轨。");
            return;
        }
        if (settings == null || !settings.HasWwiseBuildTools())
        {
            SetFailed("未配置可用的 Python / build_user_song.py / Ambisonics.wproj / WwiseConsole。请先在“工具配置”中检查路径，或使用“导入歌曲包”。");
            return;
        }

        // Pre-validate WAV readability before launching child process.
        foreach (var kv in roleToWav)
        {
            var wav = WavHeaderReader.Read(kv.Value);
            if (!wav.Valid)
            {
                SetFailed($"{StemRoleMatcher.LabelForRole(kv.Key)} 文件无效（{Path.GetFileName(kv.Value)}）：{wav.Error}");
                return;
            }
        }

        var roleSnapshot = new Dictionary<string, string>(roleToWav, StringComparer.Ordinal);
        retryAction = () => StartStemBuild(cleanTitle, roleSnapshot, muteInstrumentalByDefault, settings);

        string songId = SongLibrary.GenerateSongId();
        string bankName = "Stems_" + songId;
        string manifestDir = Path.Combine(library.UserSongsRoot, ".manifests");
        Directory.CreateDirectory(manifestDir);
        string manifestPath = Path.Combine(manifestDir, songId + ".json");
        File.WriteAllText(manifestPath, BuildManifestJson(songId, cleanTitle, roleSnapshot, muteInstrumentalByDefault),
            new UTF8Encoding(false));

        lock (sync)
        {
            cancelRequested = false;
            processExited = false;
            exitCode = 0;
            activeSongId = songId;
            activeBankName = bankName;
            activeManifestPath = manifestPath;
            activeSeparationJobDir = null;
            resultJsonLine = null;
            completedSongId = null;
            separatedFolder = null;
            state = ImportJobState.BuildingBank;
            stageText = "正在启动 SoundBank 生成任务…";
            progress = 0.05f;
            lastLog = "";
            errorMessage = "";
        }

        string args =
            $"{Quote(settings.builderScriptPath)} " +
            $"--wproj {Quote(settings.wwiseProjectPath)} " +
            $"--wwise-console {Quote(settings.wwiseConsolePath)} " +
            $"--manifest {Quote(manifestPath)} " +
            $"--output-dir {Quote(library.UserSongsRoot)} " +
            $"--platforms {library.PlatformName}";

        LaunchProcess(settings.pythonPath, args, Path.GetDirectoryName(settings.builderScriptPath));
    }

    public void StartStereoSeparation(string stereoAudioPath, ImportSettings settings)
    {
        if (IsBusy) throw new InvalidOperationException("当前已有导入任务正在进行。");
        if (string.IsNullOrWhiteSpace(stereoAudioPath) || !File.Exists(stereoAudioPath))
        {
            SetFailed("找不到所选原曲音频文件。");
            return;
        }
        if (settings == null || !settings.HasSeparationCli())
        {
            SetFailed("未检测到可调用的音源分离引擎（runtime/python.exe 与 engine/worker.py）。可在“工具配置”中指定 AudioSeparation-Demo 目录，或使用独立工具手动分离。");
            return;
        }

        string fullInput = Path.GetFullPath(stereoAudioPath);
        retryAction = () => StartStereoSeparation(fullInput, settings);

        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 4);
        string jobDir = Path.Combine(library.UserSongsRoot, "SeparationJobs", stamp);
        Directory.CreateDirectory(jobDir);
        string jobJsonPath = Path.Combine(jobDir, "job.json");
        string engineDir = Path.Combine(settings.separationToolDir, "engine");
        string workflow = string.IsNullOrEmpty(settings.separationWorkflow) ? "six_stems" : settings.separationWorkflow;
        string device = string.IsNullOrEmpty(settings.separationDevice) ? "auto" : settings.separationDevice;

        string jobJson = "{\n"
            + $"  \"engine\": \"{JsonEscape(engineDir)}\",\n"
            + $"  \"inputs\": [\"{JsonEscape(fullInput)}\"],\n"
            + "  \"preset\": {\n"
            + "    \"version\": 1,\n"
            + $"    \"workflow\": \"{JsonEscape(workflow)}\",\n"
            + $"    \"device\": \"{JsonEscape(device)}\",\n"
            + $"    \"fast\": {(settings.separationFast ? "true" : "false")},\n"
            + "    \"format\": \"wav\"\n"
            + "  }\n"
            + "}\n";
        File.WriteAllText(jobJsonPath, jobJson, new UTF8Encoding(false));

        lock (sync)
        {
            cancelRequested = false;
            processExited = false;
            exitCode = 0;
            activeSongId = null;
            activeBankName = null;
            activeManifestPath = null;
            activeSeparationJobDir = jobDir;
            resultJsonLine = null;
            completedSongId = null;
            separatedFolder = null;
            state = ImportJobState.Separating;
            stageText = "正在启动音源分离引擎…";
            progress = 0.05f;
            lastLog = "";
            errorMessage = "";
        }

        string pyExe = settings.SeparationPythonPath();
        string workerPy = settings.SeparationWorkerPath();
        LaunchProcess(pyExe, $"{Quote(workerPy)} {Quote(jobJsonPath)}", settings.separationToolDir);
    }

    public bool LaunchSeparationGui(ImportSettings settings, out string message)
    {
        if (settings == null || !settings.HasSeparationGui())
        {
            message = "未找到 AudioSeparation.exe，请在“工具配置”中设置 AudioSeparation-Demo 目录。";
            return false;
        }
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = settings.SeparationGuiPath(),
                WorkingDirectory = settings.separationToolDir,
                UseShellExecute = true
            };
            Process.Start(psi);
            message = "已打开独立音源分离工具。分离完成后，点击下方“选择分离结果目录并继续导入”。";
            return true;
        }
        catch (Exception ex)
        {
            message = "启动独立音源分离工具失败：" + ex.Message;
            return false;
        }
    }

    public SongRecord ImportSongPackage(string packagePath, string overrideTitle = null)
    {
        if (string.IsNullOrWhiteSpace(packagePath))
            throw new InvalidDataException("请输入歌曲包目录或 .zip 路径。");
        string fullPath = Path.GetFullPath(packagePath.Trim());
        string extractTemp = null;
        string rootDir = fullPath;

        try
        {
            if (File.Exists(fullPath) && fullPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                extractTemp = Path.Combine(Path.GetTempPath(), "upmix-pkg-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(extractTemp);
                ZipFile.ExtractToDirectory(fullPath, extractTemp);
                rootDir = LocatePackageRoot(extractTemp);
            }
            else if (Directory.Exists(fullPath))
            {
                rootDir = LocatePackageRoot(fullPath);
            }
            else
            {
                throw new FileNotFoundException("找不到指定的歌曲包目录或压缩包。", fullPath);
            }

            string metaPath = Path.Combine(rootDir, "song.json");
            if (!File.Exists(metaPath))
                throw new InvalidDataException("歌曲包缺少 song.json 清单文件。");

            var meta = JsonUtility.FromJson<PackageMetadata>(File.ReadAllText(metaPath, Encoding.UTF8));
            if (meta == null || string.IsNullOrWhiteSpace(meta.bank) || string.IsNullOrWhiteSpace(meta.title) ||
                meta.durationMs <= 0 || meta.roles == null || meta.roles.Length == 0)
                throw new InvalidDataException("song.json 元数据不完整或格式无效。");

            string sourceBank = Path.Combine(rootDir, "SoundBanks", library.PlatformName, meta.bank + ".bnk");
            if (!File.Exists(sourceBank))
                throw new FileNotFoundException($"歌曲包不包含当前平台（{library.PlatformName}）的 SoundBank：{meta.bank}.bnk", sourceBank);

            string installedBank = library.BankFilePath(meta.bank);
            AtomicCopyFile(sourceBank, installedBank);

            string songId = string.IsNullOrWhiteSpace(meta.id) ? SongLibrary.GenerateSongId() : meta.id;
            if (library.FindById(songId) != null) songId = SongLibrary.GenerateSongId();

            var record = new SongRecord
            {
                id = songId,
                title = string.IsNullOrWhiteSpace(overrideTitle) ? meta.title.Trim() : overrideTitle.Trim(),
                durationMs = meta.durationMs,
                bank = meta.bank,
                eventSuffix = meta.eventSuffix ?? string.Empty,
                roles = meta.roles,
                muteInstrumentalByDefault = meta.muteInstrumentalByDefault,
                isUserSong = true,
                createdUtc = string.IsNullOrEmpty(meta.createdUtc)
                    ? DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")
                    : meta.createdUtc
            };

            VerifyBankLoadableOrThrow(record.bank);
            library.AddOrUpdateUserSong(record);
            lock (sync)
            {
                state = ImportJobState.Completed;
                stageText = $"歌曲包导入完成：{record.title}";
                progress = 1f;
                errorMessage = "";
                completedSongId = record.id;
            }
            return record;
        }
        finally
        {
            if (extractTemp != null && Directory.Exists(extractTemp))
            {
                try { Directory.Delete(extractTemp, true); } catch { }
            }
        }
    }

    public void Retry()
    {
        Action action;
        lock (sync) action = retryAction;
        action?.Invoke();
    }

    public void Cancel()
    {
        Process proc;
        string bankToClean;
        string manifestToClean;
        lock (sync)
        {
            cancelRequested = true;
            proc = activeProcess;
            bankToClean = activeBankName;
            manifestToClean = activeManifestPath;
            state = ImportJobState.Cancelled;
            stageText = "已取消导入，未写入曲库。";
            errorMessage = "";
        }
        KillProcessTree(proc);
        CleanupIncompleteArtifacts(bankToClean, manifestToClean);
    }

    public void PollOnMainThread()
    {
        bool exited;
        bool wasCancelled;
        int code;
        ImportJobState currentState;
        string resultLine;
        string bankName;
        string manifestPath;
        string jobDir;

        lock (sync)
        {
            if (!processExited) return;
            processExited = false;
            exited = true;
            wasCancelled = cancelRequested;
            code = exitCode;
            currentState = state;
            resultLine = resultJsonLine;
            bankName = activeBankName;
            manifestPath = activeManifestPath;
            jobDir = activeSeparationJobDir;
            activeProcess?.Dispose();
            activeProcess = null;
        }

        if (!exited) return;
        if (wasCancelled)
        {
            CleanupIncompleteArtifacts(bankName, manifestPath);
            return;
        }

        if (currentState == ImportJobState.BuildingBank)
        {
            TryDeleteFile(manifestPath);
            if (code != 0 || string.IsNullOrEmpty(resultLine))
            {
                CleanupIncompleteArtifacts(bankName, null);
                SetFailed(string.IsNullOrEmpty(errorMessage)
                    ? $"SoundBank 生成失败（退出码 {code}）。{lastLog}"
                    : errorMessage);
                return;
            }
            try
            {
                var meta = JsonUtility.FromJson<PackageMetadata>(resultLine);
                if (meta == null || string.IsNullOrEmpty(meta.id) || string.IsNullOrEmpty(meta.bank))
                    throw new InvalidDataException("生成器返回的歌曲元数据无效。");

                lock (sync) { stageText = "正在验证 Wwise SoundBank 加载…"; progress = 0.95f; }
                VerifyBankLoadableOrThrow(meta.bank);

                var record = new SongRecord
                {
                    id = meta.id,
                    title = meta.title,
                    durationMs = meta.durationMs,
                    bank = meta.bank,
                    eventSuffix = meta.eventSuffix,
                    roles = meta.roles,
                    muteInstrumentalByDefault = meta.muteInstrumentalByDefault,
                    isUserSong = true,
                    createdUtc = meta.createdUtc
                };
                library.AddOrUpdateUserSong(record);
                lock (sync)
                {
                    state = ImportJobState.Completed;
                    stageText = $"导入完成：{record.title}";
                    progress = 1f;
                    completedSongId = record.id;
                }
            }
            catch (Exception ex)
            {
                CleanupIncompleteArtifacts(bankName, null);
                SetFailed("音库校验或登记失败：" + ex.Message);
            }
        }
        else if (currentState == ImportJobState.Separating)
        {
            if (code != 0)
            {
                SetFailed(string.IsNullOrEmpty(errorMessage)
                    ? $"音源分离失败（退出码 {code}）。{lastLog}"
                    : errorMessage);
                return;
            }
            string outputFolder = FindSeparatedSongFolder(jobDir);
            if (string.IsNullOrEmpty(outputFolder))
            {
                SetFailed("分离任务结束但未找到输出 WAV 文件。");
                return;
            }
            lock (sync)
            {
                state = ImportJobState.SeparationCompleted;
                stageText = "音源分离完成，请确认分轨角色并入库。";
                progress = 1f;
                separatedFolder = outputFolder;
            }
        }
    }

    private void VerifyBankLoadableOrThrow(string bankName)
    {
        if (!AkUnitySoundEngine.IsInitialized())
            throw new InvalidOperationException("Wwise 音频引擎尚未初始化，无法验证 SoundBank。");
        var reg = library.EnsureBasePathRegistered();
        if (reg != AKRESULT.AK_Success)
            throw new IOException($"无法注册用户音库路径：{reg}");
        using (var probe = LoadedSoundBank.Load(bankName, out var loadRes))
        {
            if (probe == null)
                throw new IOException($"Wwise 无法加载生成的 SoundBank（{bankName}）：{loadRes}");
        }
    }

    private void LaunchProcess(string fileName, string arguments, string workingDir)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                WorkingDirectory = string.IsNullOrEmpty(workingDir) ? Environment.CurrentDirectory : workingDir,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            psi.EnvironmentVariables["PYTHONUTF8"] = "1";

            var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
            proc.OutputDataReceived += (_, e) => { if (e.Data != null) HandleOutputLine(e.Data, false); };
            proc.ErrorDataReceived += (_, e) => { if (e.Data != null) HandleOutputLine(e.Data, true); };
            proc.Exited += (_, __) =>
            {
                lock (sync)
                {
                    try { exitCode = proc.ExitCode; } catch { exitCode = -1; }
                    processExited = true;
                }
            };

            lock (sync) activeProcess = proc;
            proc.Start();
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();
        }
        catch (Exception ex)
        {
            SetFailed("启动外部进程失败：" + ex.Message);
        }
    }

    private void HandleOutputLine(string line, bool isErr)
    {
        string trimmed = line.Trim();
        if (trimmed.Length == 0) return;
        lock (sync)
        {
            if (cancelRequested) return;
            if (trimmed.StartsWith("@result ", StringComparison.Ordinal))
            {
                resultJsonLine = trimmed.Substring("@result ".Length).Trim();
                return;
            }
            if (trimmed.StartsWith("@stage ", StringComparison.Ordinal))
            {
                string payload = trimmed.Substring("@stage ".Length).Trim();
                var m = WorkerStageRegex.Match(trimmed);
                if (m.Success)
                {
                    int idx = int.Parse(m.Groups[1].Value);
                    int total = Math.Max(1, int.Parse(m.Groups[2].Value));
                    string label = m.Groups[3].Value;
                    stageText = $"音源分离 ({idx}/{total})：{label}";
                    progress = Mathf.Clamp01((idx - 1f) / total + 0.05f);
                }
                else
                {
                    try
                    {
                        var st = JsonUtility.FromJson<StagePayload>(payload);
                        if (st != null)
                        {
                            if (!string.IsNullOrEmpty(st.message)) stageText = st.message;
                            if (st.progress > 0f) progress = Mathf.Clamp01(st.progress);
                            if (st.stage == "error" && !string.IsNullOrEmpty(st.message)) errorMessage = st.message;
                        }
                    }
                    catch { }
                }
                return;
            }

            var pct = PercentRegex.Match(trimmed);
            if (pct.Success && int.TryParse(pct.Groups[1].Value, out int p))
                progress = Mathf.Clamp01(p / 100f);

            lastLog = trimmed.Length > 160 ? trimmed.Substring(0, 160) : trimmed;
            if (isErr && trimmed.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase))
                errorMessage = trimmed.Substring("ERROR:".Length).Trim();
        }
    }

    private void SetFailed(string message)
    {
        lock (sync)
        {
            state = ImportJobState.Failed;
            errorMessage = message;
            stageText = "导入失败";
        }
    }

    private void CleanupIncompleteArtifacts(string bankName, string manifestPath)
    {
        TryDeleteFile(manifestPath);
        if (!string.IsNullOrEmpty(bankName))
        {
            // Only remove bank if no existing library song references it.
            bool inUse = false;
            foreach (var s in library.AllSongs)
                if (string.Equals(s.bank, bankName, StringComparison.OrdinalIgnoreCase)) { inUse = true; break; }
            if (!inUse) TryDeleteFile(library.BankFilePath(bankName));
        }
    }

    private static string FindSeparatedSongFolder(string jobDir)
    {
        if (string.IsNullOrEmpty(jobDir) || !Directory.Exists(jobDir)) return null;
        foreach (string sub in Directory.GetDirectories(jobDir))
        {
            if (Directory.GetFiles(sub, "*.wav", SearchOption.AllDirectories).Length > 0)
                return sub;
        }
        return Directory.GetFiles(jobDir, "*.wav", SearchOption.TopDirectoryOnly).Length > 0 ? jobDir : null;
    }

    private static string LocatePackageRoot(string dir)
    {
        if (File.Exists(Path.Combine(dir, "song.json"))) return dir;
        foreach (string sub in Directory.GetDirectories(dir))
            if (File.Exists(Path.Combine(sub, "song.json"))) return sub;
        return dir;
    }

    private static void AtomicCopyFile(string source, string destination)
    {
        string dir = Path.GetDirectoryName(destination);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.Copy(source, temp, true);
            if (File.Exists(destination)) File.Replace(temp, destination, null);
            else File.Move(temp, destination);
        }
        finally
        {
            TryDeleteFile(temp);
        }
    }

    private static void TryDeleteFile(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static void KillProcessTree(Process proc)
    {
        if (proc == null) return;
        try
        {
            if (proc.HasExited) return;
            if (Application.platform == RuntimePlatform.WindowsEditor || Application.platform == RuntimePlatform.WindowsPlayer)
            {
                var killer = Process.Start(new ProcessStartInfo
                {
                    FileName = "taskkill",
                    Arguments = $"/PID {proc.Id} /T /F",
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                killer?.WaitForExit(3000);
            }
            if (!proc.HasExited) proc.Kill();
        }
        catch { }
    }

    private static string BuildManifestJson(string songId, string title, Dictionary<string, string> roles, bool muteInst)
    {
        var sb = new StringBuilder();
        sb.Append("{\n");
        sb.Append($"  \"id\": \"{JsonEscape(songId)}\",\n");
        sb.Append($"  \"title\": \"{JsonEscape(title)}\",\n");
        sb.Append($"  \"muteInstrumentalByDefault\": {(muteInst ? "true" : "false")},\n");
        sb.Append("  \"roles\": {\n");
        int i = 0;
        foreach (var kv in roles)
        {
            sb.Append($"    \"{JsonEscape(kv.Key)}\": \"{JsonEscape(kv.Value)}\"");
            if (++i < roles.Count) sb.Append(',');
            sb.Append('\n');
        }
        sb.Append("  }\n}\n");
        return sb.ToString();
    }

    private static string Quote(string arg) => "\"" + (arg ?? string.Empty).Replace("\"", "\\\"") + "\"";

    private static string JsonEscape(string s)
    {
        if (string.IsNullOrEmpty(s)) return string.Empty;
        return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");
    }

    public void Dispose()
    {
        if (IsBusy) Cancel();
        lock (sync)
        {
            activeProcess?.Dispose();
            activeProcess = null;
        }
    }
}
