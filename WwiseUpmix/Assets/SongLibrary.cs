using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

[Serializable]
internal sealed class SongRecord
{
    public string id;
    public string title;
    public int durationMs;
    public string bank;
    public string eventSuffix;
    public string[] roles;
    public bool muteInstrumentalByDefault;
    public bool isUserSong;
    public string createdUtc;

    public bool HasRole(string role)
    {
        if (string.IsNullOrEmpty(role) || roles == null) return false;
        for (int i = 0; i < roles.Length; i++)
            if (string.Equals(roles[i], role, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    // Only mute a composite backing when there are separate instrumental parts.
    // Imported songs retain the overlap choice recorded during import.
    public bool DefaultMute(string role)
    {
        return role == "Instrumental" && muteInstrumentalByDefault &&
            (HasRole("Drums") || HasRole("Bass") || HasRole("Piano") || HasRole("Guitar") || HasRole("Other"));
    }

    public static string RoleFromEvent(string baseEventName)
    {
        const string prefix = "Play_Stem_";
        if (string.IsNullOrEmpty(baseEventName)) return string.Empty;
        return baseEventName.StartsWith(prefix, StringComparison.Ordinal)
            ? baseEventName.Substring(prefix.Length)
            : baseEventName;
    }

    public string EventNameFor(string baseEventName)
    {
        if (string.IsNullOrEmpty(baseEventName)) return null;
        if (!HasRole(RoleFromEvent(baseEventName))) return null;
        return string.IsNullOrEmpty(eventSuffix) ? baseEventName : baseEventName + eventSuffix;
    }
}

internal sealed class SongLibrary
{
    [Serializable]
    private sealed class LibraryFile
    {
        public int schemaVersion = 1;
        public SongRecord[] songs = Array.Empty<SongRecord>();
    }

    public static readonly string[] AllRoleNames =
    {
        "Vocal", "Harmony", "Bass", "Drums", "Guitar", "Piano", "Other", "Instrumental"
    };

    private readonly List<SongRecord> builtInSongs = new List<SongRecord>();
    private readonly List<SongRecord> userSongs = new List<SongRecord>();
    private readonly List<SongRecord> allSongs = new List<SongRecord>();
    private readonly Dictionary<string, SongRecord> byId = new Dictionary<string, SongRecord>(StringComparer.Ordinal);

    public string UserSongsRoot { get; }
    public string PlatformName { get; }
    public string LibraryPath => Path.Combine(UserSongsRoot, "library.json");
    public string UserBankPlatformDir => Path.Combine(UserSongsRoot, "SoundBanks", PlatformName);
    public IReadOnlyList<SongRecord> AllSongs => allSongs;
    public int BuiltInCount => builtInSongs.Count;
    public int UserSongCount => userSongs.Count;

    public SongLibrary(string userSongsRoot, string platformName, IEnumerable<SongRecord> builtIn)
    {
        UserSongsRoot = Path.GetFullPath(userSongsRoot);
        PlatformName = string.IsNullOrEmpty(platformName) ? "Windows" : platformName;
        if (builtIn != null)
        {
            foreach (var song in builtIn)
            {
                if (song != null && !string.IsNullOrEmpty(song.id))
                    builtInSongs.Add(song);
            }
        }
        ReloadUserSongs();
    }

    public static string DefaultRoot() => Path.Combine(Application.persistentDataPath, "UserSongs");

    public static string GenerateSongId()
    {
        string stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
        string suffix = Guid.NewGuid().ToString("N").Substring(0, 6);
        return $"usr_{stamp}_{suffix}";
    }

    public string BankFilePath(string bankName) => Path.Combine(UserBankPlatformDir, bankName + ".bnk");

    public AKRESULT EnsureBasePathRegistered()
    {
        Directory.CreateDirectory(UserBankPlatformDir);
        return LoadedSoundBank.RegisterBasePath(UserBankPlatformDir);
    }

    public SongRecord FindById(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        return byId.TryGetValue(id, out var song) ? song : null;
    }

    public string DisplayTitle(string id)
    {
        var song = FindById(id);
        return song != null ? song.title : (id ?? string.Empty);
    }

    public void ReloadUserSongs()
    {
        userSongs.Clear();
        if (File.Exists(LibraryPath))
        {
            try
            {
                string raw = File.ReadAllText(LibraryPath);
                var data = JsonUtility.FromJson<LibraryFile>(raw);
                if (data != null && data.songs != null)
                {
                    foreach (var record in data.songs)
                    {
                        if (!IsValidUserSong(record)) continue;
                        if (!File.Exists(BankFilePath(record.bank)))
                        {
                            Debug.LogWarning($"跳过缺少 SoundBank 的用户歌曲《{record.title}》({record.id}): {BankFilePath(record.bank)}");
                            continue;
                        }
                        record.isUserSong = true;
                        userSongs.Add(record);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"读取用户曲库失败（将仅加载内置曲目）：{ex.Message}");
            }
        }
        RebuildIndex();
    }

    public void AddOrUpdateUserSong(SongRecord record)
    {
        if (!IsValidUserSong(record))
            throw new InvalidDataException("用户歌曲元数据不完整。");
        string bankPath = BankFilePath(record.bank);
        if (!File.Exists(bankPath))
            throw new FileNotFoundException("找不到用户歌曲 SoundBank，无法登记曲库。", bankPath);

        record.isUserSong = true;
        int existing = userSongs.FindIndex(s => string.Equals(s.id, record.id, StringComparison.Ordinal));
        if (existing >= 0) userSongs[existing] = record;
        else userSongs.Add(record);
        SaveUserSongs();
        RebuildIndex();
    }

    public bool RemoveUserSong(string id, bool deleteBankFile = false)
    {
        int index = userSongs.FindIndex(s => string.Equals(s.id, id, StringComparison.Ordinal));
        if (index < 0) return false;
        string bankName = userSongs[index].bank;
        userSongs.RemoveAt(index);
        SaveUserSongs();
        RebuildIndex();
        if (deleteBankFile && !string.IsNullOrEmpty(bankName))
        {
            bool stillReferenced = userSongs.Exists(s => string.Equals(s.bank, bankName, StringComparison.OrdinalIgnoreCase));
            if (!stillReferenced)
            {
                string bankPath = BankFilePath(bankName);
                if (File.Exists(bankPath)) File.Delete(bankPath);
            }
        }
        return true;
    }

    private static bool IsValidUserSong(SongRecord record)
    {
        return record != null
            && !string.IsNullOrWhiteSpace(record.id)
            && !string.IsNullOrWhiteSpace(record.title)
            && !string.IsNullOrWhiteSpace(record.bank)
            && record.durationMs > 0
            && record.roles != null
            && record.roles.Length > 0;
    }

    private void SaveUserSongs()
    {
        Directory.CreateDirectory(UserSongsRoot);
        var payload = new LibraryFile { schemaVersion = 1, songs = userSongs.ToArray() };
        string temp = LibraryPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonUtility.ToJson(payload, true));
            if (File.Exists(LibraryPath)) File.Replace(temp, LibraryPath, null);
            else File.Move(temp, LibraryPath);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    private void RebuildIndex()
    {
        allSongs.Clear();
        byId.Clear();
        foreach (var song in builtInSongs)
        {
            allSongs.Add(song);
            byId[song.id] = song;
        }
        foreach (var song in userSongs)
        {
            if (byId.ContainsKey(song.id)) continue;
            allSongs.Add(song);
            byId[song.id] = song;
        }
    }
}
