using System;
using System.IO;
using UnityEngine;

[Serializable]
internal sealed class SpatialLayout
{
    [Serializable]
    public sealed class Entry
    {
        public string track;
        public string sourceSong;
        public Vector3 position;
        public bool followStage;
        public bool muted;
        public float decibels;
        public bool solo;
        public Vector3 eqDb;
        public bool bypassEq;
        public float roomSend;
    }

    public int version;
    public string song;
    public Entry[] objects;
    public bool hallPreset;
    public bool hasMix;
    public int roomPreset;
    public bool bypassEffects;
    public bool bypassRoom;
    public bool bypassReflections;
    public int reflectionProfile;

    public bool HasMixSettings()
    {
        // A route alone is not a mix snapshot. Song changes retain per-track levels.
        if (hasMix || roomPreset != 0 || bypassEffects || bypassRoom)
            return true;
        if (objects == null) return false;
        for (int i = 0; i < objects.Length; i++)
        {
            var e = objects[i];
            if (e != null && (e.decibels != 0f || e.solo || e.bypassEq || e.roomSend != 0f || e.eqDb != Vector3.zero))
                return true;
        }
        return false;
    }

    public static string DefaultPath(string directory, string songName) =>
        Path.Combine(directory, songName + ".spatial.json");

    public static string ResolvePath(string rawPath, string defaultDirectory)
    {
        string path = (rawPath ?? string.Empty).Trim();
        if (path.Length == 0) throw new IOException("请输入预设文件名或路径。");
        if (path.StartsWith("~/", StringComparison.Ordinal) || path.StartsWith("~\\", StringComparison.Ordinal))
            path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), path.Substring(2));
        if (!Path.IsPathRooted(path)) path = Path.Combine(defaultDirectory, path);
        return Path.GetFullPath(path);
    }

    public static SpatialLayout Load(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists) throw new FileNotFoundException("找不到预设文件。", path);
        if (file.Length > 4 * 1024 * 1024) throw new InvalidDataException("预设文件超过 4 MB。");
        return JsonUtility.FromJson<SpatialLayout>(File.ReadAllText(path));
    }

    public void Save(string path)
    {
        path = Path.GetFullPath(path);
        string dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonUtility.ToJson(this, true));
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
