using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

internal sealed class StemCandidate
{
    public string FilePath;
    public string FileName;
    public WavInfo Info;
    public string AssignedRole; // null or "" means Skip
}

internal sealed class StemScanResult
{
    public string FolderPath;
    public string SuggestedTitle;
    public List<StemCandidate> Candidates = new List<StemCandidate>();
    public List<string> DuplicateRoles = new List<string>();
    public bool Aligned = true;
    public int DurationSpreadMs;
    public bool InstrumentalOverlap;
    public int SelectedValidCount;

    public void RecomputeValidation()
    {
        DuplicateRoles.Clear();
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int minMs = int.MaxValue, maxMs = 0;
        SelectedValidCount = 0;
        bool hasInst = false, hasSubInst = false;

        foreach (var item in Candidates)
        {
            if (string.IsNullOrEmpty(item.AssignedRole) || !item.Info.Valid) continue;
            SelectedValidCount++;
            counts.TryGetValue(item.AssignedRole, out int c);
            counts[item.AssignedRole] = c + 1;
            if (item.Info.DurationMs < minMs) minMs = item.Info.DurationMs;
            if (item.Info.DurationMs > maxMs) maxMs = item.Info.DurationMs;
            if (string.Equals(item.AssignedRole, "Instrumental", StringComparison.OrdinalIgnoreCase))
                hasInst = true;
            else if (IsInstrumentSubRole(item.AssignedRole))
                hasSubInst = true;
        }

        foreach (var kv in counts)
            if (kv.Value > 1) DuplicateRoles.Add(kv.Key);
        DuplicateRoles.Sort(StringComparer.Ordinal);

        if (SelectedValidCount > 1 && maxMs >= minMs)
        {
            DurationSpreadMs = maxMs - minMs;
            Aligned = DurationSpreadMs <= AlignmentToleranceMs;
        }
        else
        {
            DurationSpreadMs = 0;
            Aligned = true;
        }
        InstrumentalOverlap = hasInst && hasSubInst;
    }

    public const int AlignmentToleranceMs = 100;

    public static bool IsInstrumentSubRole(string role)
    {
        return string.Equals(role, "Bass", StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, "Drums", StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, "Guitar", StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, "Piano", StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, "Other", StringComparison.OrdinalIgnoreCase);
    }

    public Dictionary<string, string> BuildRoleMap()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in Candidates)
        {
            if (!item.Info.Valid || string.IsNullOrEmpty(item.AssignedRole)) continue;
            map[item.AssignedRole] = item.FilePath;
        }
        return map;
    }
}

internal static class StemRoleMatcher
{
    public const int AlignmentToleranceMs = 100;

    public static readonly string[] RoleIds =
    {
        "Vocal", "Harmony", "Bass", "Drums", "Guitar", "Piano", "Other", "Instrumental"
    };

    public static readonly string[] RoleLabels =
    {
        "人声", "和声", "贝斯", "鼓", "吉他", "钢琴", "其他乐器", "伴奏"
    };

    private static readonly (string Role, Regex Pattern)[] Patterns =
    {
        ("Harmony", new Regex(@"(和声|伴唱|合声|vocals_instrumental|backing[_\-\s]?vocals?|harmony|\bbgv\b|chorus)", RegexOptions.IgnoreCase)),
        ("Vocal", new Regex(@"(人声|主唱|noreverb|lead[_\-\s]?vocals?|vocals?|(?<![a-z])lead(?![a-z]))", RegexOptions.IgnoreCase)),
        ("Instrumental", new Regex(@"(伴奏|器乐|纯音乐|instrumental|accompaniment|karaoke|no[_\-\s]?vocals|(?<![a-z])inst(?![a-z]))", RegexOptions.IgnoreCase)),
        ("Drums", new Regex(@"(drums?|打击乐|架子鼓|鼓)", RegexOptions.IgnoreCase)),
        ("Bass", new Regex(@"(bass|贝斯|贝司|低音)", RegexOptions.IgnoreCase)),
        ("Guitar", new Regex(@"(guitar|吉他)", RegexOptions.IgnoreCase)),
        ("Piano", new Regex(@"(piano|钢琴|键盘|keyboard|(?<![a-z])keys(?![a-z]))", RegexOptions.IgnoreCase)),
        ("Other", new Regex(@"(other|其他|其它|笛|弦乐|管乐|乐器)", RegexOptions.IgnoreCase)),
    };

    private static readonly Regex ReverbOnly = new Regex(@"(^|[\s_\-\(（])reverb($|[\s_\-\)）])", RegexOptions.IgnoreCase);

    public static string LabelForRole(string role)
    {
        if (string.IsNullOrEmpty(role)) return "跳过";
        int idx = Array.IndexOf(RoleIds, role);
        return idx >= 0 ? RoleLabels[idx] : role;
    }

    public static bool IsInstrumentSubRole(string role)
    {
        return string.Equals(role, "Bass", StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, "Drums", StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, "Guitar", StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, "Piano", StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, "Other", StringComparison.OrdinalIgnoreCase);
    }

    public static string DetectRole(string fileName)
    {
        string stem = Path.GetFileNameWithoutExtension(fileName ?? string.Empty);
        if (string.IsNullOrEmpty(stem)) return null;
        if (ReverbOnly.IsMatch(stem) && stem.IndexOf("noreverb", StringComparison.OrdinalIgnoreCase) < 0)
            return null;
        for (int i = 0; i < Patterns.Length; i++)
            if (Patterns[i].Pattern.IsMatch(stem)) return Patterns[i].Role;
        return null;
    }

    public static StemScanResult ScanFolder(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            throw new DirectoryNotFoundException("找不到分轨文件夹：" + folderPath);

        string full = Path.GetFullPath(folderPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var wavs = CollectWavs(full);
        var result = new StemScanResult
        {
            FolderPath = full,
            SuggestedTitle = SuggestTitle(full)
        };

        foreach (string wav in wavs)
        {
            var info = WavHeaderReader.Read(wav);
            string relName = wav.StartsWith(full, StringComparison.OrdinalIgnoreCase)
                ? wav.Substring(full.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                : Path.GetFileName(wav);
            string detected = info.Valid ? DetectRole(Path.GetFileName(wav)) : null;
            // In dry_vocals multi-stage outputs (01 人声分离 / 02 去和声 / 03 去混响),
            // avoid picking intermediate stage vocals/instrumental as duplicates by default.
            if (detected != null && relName.Contains("01 ") && string.Equals(detected, "Vocal", StringComparison.Ordinal))
            {
                if (wavs.Exists(w => w.IndexOf("noreverb", StringComparison.OrdinalIgnoreCase) >= 0))
                    detected = null;
            }
            else if (detected != null && relName.Contains("02 ") && string.Equals(detected, "Instrumental", StringComparison.Ordinal))
            {
                detected = "Harmony";
            }
            else if (detected != null && relName.Contains("02 ") && string.Equals(detected, "Vocal", StringComparison.Ordinal))
            {
                if (wavs.Exists(w => w.IndexOf("noreverb", StringComparison.OrdinalIgnoreCase) >= 0))
                    detected = null;
            }
            result.Candidates.Add(new StemCandidate
            {
                FilePath = wav,
                FileName = relName,
                Info = info,
                AssignedRole = detected
            });
        }
        result.RecomputeValidation();
        return result;
    }

    private static string SuggestTitle(string folderPath)
    {
        string name = Path.GetFileName(folderPath);
        if (string.IsNullOrEmpty(name)) return "新导入歌曲";
        // Strip leading "01 " prefix produced by AudioSeparation-Demo worker.
        var m = Regex.Match(name, @"^\d{2}\s+(.+)$");
        return m.Success ? m.Groups[1].Value.Trim() : name;
    }

    private static List<string> CollectWavs(string folder)
    {
        var files = new List<string>(Directory.GetFiles(folder, "*.wav", SearchOption.TopDirectoryOnly));
        if (files.Count == 0)
        {
            foreach (string sub in Directory.GetDirectories(folder))
                files.AddRange(Directory.GetFiles(sub, "*.wav", SearchOption.TopDirectoryOnly));
        }
        files.Sort(StringComparer.OrdinalIgnoreCase);
        return files;
    }
}
