using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

internal static class NativeFilePicker
{
    public static string PickFolder(string title, string initialDirectory = null)
    {
#if UNITY_EDITOR
        string start = Directory.Exists(initialDirectory) ? initialDirectory : "";
        return EditorUtility.OpenFolderPanel(title, start, "");
#elif UNITY_STANDALONE_WIN
        string safeTitle = EscapePowerShell(title ?? "选择文件夹");
        string initLine = !string.IsNullOrEmpty(initialDirectory) && Directory.Exists(initialDirectory)
            ? $"$d.SelectedPath = '{EscapePowerShell(initialDirectory)}';"
            : "";
        string script =
            "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8; " +
            "Add-Type -AssemblyName System.Windows.Forms; " +
            "$d = New-Object System.Windows.Forms.FolderBrowserDialog; " +
            $"$d.Description = '{safeTitle}'; {initLine} " +
            "if ($d.ShowDialog() -eq [System.Windows.Forms.DialogResult]::OK) { Write-Output $d.SelectedPath }";
        return RunWindowsDialog(script);
#elif UNITY_STANDALONE_OSX
        string safeTitle = (title ?? "选择文件夹").Replace("\"", "\\\"");
        return RunOsascript($"POSIX path of (choose folder with prompt \"{safeTitle}\")");
#else
        return null;
#endif
    }

    public static string PickFile(string title, string filterName, string[] extensions, string initialDirectory = null)
    {
#if UNITY_EDITOR
        string start = Directory.Exists(initialDirectory) ? initialDirectory : "";
        string ext = extensions != null && extensions.Length > 0 ? string.Join(",", extensions) : "";
        return EditorUtility.OpenFilePanel(title, start, ext);
#elif UNITY_STANDALONE_WIN
        string safeTitle = EscapePowerShell(title ?? "选择文件");
        string pattern = extensions != null && extensions.Length > 0
            ? "*." + string.Join(";*.", extensions)
            : "*.*";
        string filter = $"{EscapePowerShell(filterName ?? "文件")} ({pattern})|{pattern}|所有文件 (*.*)|*.*";
        string initLine = !string.IsNullOrEmpty(initialDirectory) && Directory.Exists(initialDirectory)
            ? $"$d.InitialDirectory = '{EscapePowerShell(initialDirectory)}';"
            : "";
        string script =
            "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8; " +
            "Add-Type -AssemblyName System.Windows.Forms; " +
            "$d = New-Object System.Windows.Forms.OpenFileDialog; " +
            $"$d.Title = '{safeTitle}'; $d.Filter = '{filter}'; {initLine} " +
            "if ($d.ShowDialog() -eq [System.Windows.Forms.DialogResult]::OK) { Write-Output $d.FileName }";
        return RunWindowsDialog(script);
#elif UNITY_STANDALONE_OSX
        string safeTitle = (title ?? "选择文件").Replace("\"", "\\\"");
        return RunOsascript($"POSIX path of (choose file with prompt \"{safeTitle}\")");
#else
        return null;
#endif
    }

    private static string EscapePowerShell(string value) => (value ?? string.Empty).Replace("'", "''");

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
    private static string RunWindowsDialog(string script)
    {
        try
        {
            string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -STA -EncodedCommand {encoded}",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
            };
            using (var proc = Process.Start(psi))
            {
                if (proc == null) return null;
                string output = proc.StandardOutput.ReadToEnd().Trim();
                proc.WaitForExit();
                return string.IsNullOrEmpty(output) ? null : output;
            }
        }
        catch (Exception ex)
        {
            UnityEngine.Debug.LogWarning("无法打开系统文件选择框：" + ex.Message);
            return null;
        }
    }
#endif

#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
    private static string RunOsascript(string script)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "/usr/bin/osascript",
                Arguments = "-e \"" + script.Replace("\"", "\\\"") + "\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
            };
            using (var proc = Process.Start(psi))
            {
                if (proc == null) return null;
                string output = proc.StandardOutput.ReadToEnd().Trim();
                proc.WaitForExit();
                return proc.ExitCode == 0 && !string.IsNullOrEmpty(output) ? output : null;
            }
        }
        catch (Exception ex)
        {
            UnityEngine.Debug.LogWarning("无法打开系统文件选择框：" + ex.Message);
            return null;
        }
    }
#endif
}
