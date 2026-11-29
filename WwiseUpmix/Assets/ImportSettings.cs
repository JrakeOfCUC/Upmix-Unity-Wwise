using System;
using System.IO;
using UnityEngine;

[Serializable]
internal sealed class ImportSettings
{
    public string pythonPath;
    public string builderScriptPath;
    public string wwiseProjectPath;
    public string wwiseConsolePath;
    public string separationToolDir;
    public string separationWorkflow = "six_stems";
    public string separationDevice = "auto";
    public bool separationFast = false;

    public static string DefaultSettingsPath(string userSongsRoot) =>
        Path.Combine(userSongsRoot, "import_settings.json");

    public bool HasWwiseBuildTools()
    {
        return !string.IsNullOrWhiteSpace(pythonPath)
            && !string.IsNullOrWhiteSpace(builderScriptPath) && File.Exists(builderScriptPath)
            && !string.IsNullOrWhiteSpace(wwiseProjectPath) && File.Exists(wwiseProjectPath)
            && !string.IsNullOrWhiteSpace(wwiseConsolePath) && File.Exists(wwiseConsolePath);
    }

    public string SeparationPythonPath() =>
        string.IsNullOrWhiteSpace(separationToolDir) ? null : Path.Combine(separationToolDir, "runtime", "python.exe");

    public string SeparationWorkerPath() =>
        string.IsNullOrWhiteSpace(separationToolDir) ? null : Path.Combine(separationToolDir, "engine", "worker.py");

    public string SeparationGuiPath() =>
        string.IsNullOrWhiteSpace(separationToolDir) ? null : Path.Combine(separationToolDir, "AudioSeparation.exe");

    public bool HasSeparationCli()
    {
        string py = SeparationPythonPath();
        string worker = SeparationWorkerPath();
        return !string.IsNullOrEmpty(py) && File.Exists(py)
            && !string.IsNullOrEmpty(worker) && File.Exists(worker);
    }

    public bool HasSeparationGui()
    {
        string exe = SeparationGuiPath();
        return !string.IsNullOrEmpty(exe) && File.Exists(exe);
    }

    public static ImportSettings LoadOrDetect(string userSongsRoot)
    {
        ImportSettings settings = null;
        string path = DefaultSettingsPath(userSongsRoot);
        if (File.Exists(path))
        {
            try { settings = JsonUtility.FromJson<ImportSettings>(File.ReadAllText(path)); }
            catch { settings = null; }
        }
        if (settings == null) settings = new ImportSettings();
        settings.FillDetectedDefaults();
        return settings;
    }

    public void Save(string userSongsRoot)
    {
        Directory.CreateDirectory(userSongsRoot);
        string path = DefaultSettingsPath(userSongsRoot);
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

    public void FillDetectedDefaults()
    {
        if (string.IsNullOrWhiteSpace(pythonPath))
            pythonPath = DetectPython();
        if (string.IsNullOrWhiteSpace(builderScriptPath) || !File.Exists(builderScriptPath))
            builderScriptPath = DetectRelativeUp("build_user_song.py") ?? builderScriptPath ?? string.Empty;
        if (string.IsNullOrWhiteSpace(wwiseProjectPath) || !File.Exists(wwiseProjectPath))
            wwiseProjectPath = DetectWwiseProject() ?? wwiseProjectPath ?? string.Empty;
        if (string.IsNullOrWhiteSpace(wwiseConsolePath) || !File.Exists(wwiseConsolePath))
            wwiseConsolePath = DetectWwiseConsole() ?? wwiseConsolePath ?? string.Empty;
        if (string.IsNullOrWhiteSpace(separationToolDir) || !Directory.Exists(separationToolDir))
            separationToolDir = DetectSeparationDir() ?? separationToolDir ?? string.Empty;
        if (string.IsNullOrWhiteSpace(separationWorkflow)) separationWorkflow = "six_stems";
        if (string.IsNullOrWhiteSpace(separationDevice)) separationDevice = "auto";
    }

    private static string DetectPython()
    {
        string[] candidates =
        {
            @"C:\Program Files\Python313\python.exe",
            @"C:\Program Files\Python312\python.exe",
            @"C:\Program Files\Python311\python.exe",
            "/usr/bin/python3",
            "/opt/homebrew/bin/python3"
        };
        foreach (string c in candidates)
            if (File.Exists(c)) return c;
        return Application.platform == RuntimePlatform.OSXPlayer || Application.platform == RuntimePlatform.OSXEditor
            ? "python3" : "python";
    }

    private static string DetectRelativeUp(string fileName)
    {
        var dir = new DirectoryInfo(Application.dataPath);
        for (int depth = 0; depth < 6 && dir != null; depth++, dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, fileName);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    private static string DetectWwiseProject()
    {
        string[] candidates =
        {
            @"D:\Wwise\WwiseProjects\Ambisonics\Ambisonics.wproj",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), @"WwiseProjects\Ambisonics\Ambisonics.wproj"),
        };
        foreach (string c in candidates)
            if (File.Exists(c)) return c;
        return null;
    }

    private static string DetectWwiseConsole()
    {
        string[] candidates =
        {
            @"D:\Wwise\Wwise_2025.1.8.9170\Authoring\x64\Release\bin\WwiseConsole.exe",
            @"C:\Program Files (x86)\Audiokinetic\Wwise2025.1.8.9170\Authoring\x64\Release\bin\WwiseConsole.exe",
            "/Applications/Audiokinetic/Wwise2025.1.8.9170/Wwise.app/Contents/Tools/WwiseConsole.sh",
        };
        foreach (string c in candidates)
            if (File.Exists(c)) return c;
        return null;
    }

    private static string DetectSeparationDir()
    {
        var dir = new DirectoryInfo(Application.dataPath);
        for (int depth = 0; depth < 6 && dir != null; depth++, dir = dir.Parent)
        {
            string[] names = { "AudioSeparation-Demo", Path.Combine("Tools", "AudioSeparation-Demo") };
            foreach (string name in names)
            {
                string candidate = Path.Combine(dir.FullName, name);
                if (File.Exists(Path.Combine(candidate, "engine", "worker.py")) ||
                    File.Exists(Path.Combine(candidate, "AudioSeparation.exe")))
                    return candidate;
            }
        }
        return null;
    }
}
