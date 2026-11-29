using System;
using System.Collections.Generic;
using System.IO;

// AK_BankAlreadyLoaded borrows a bank owned by another component.
internal sealed class LoadedSoundBank : IDisposable
{
    private static readonly HashSet<string> RegisteredBasePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    private readonly uint id;
    private bool owned;

    private LoadedSoundBank(uint id, bool owned)
    {
        this.id = id;
        this.owned = owned;
    }

    public static AKRESULT RegisterBasePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return AKRESULT.AK_InvalidParameter;
        string full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!Directory.Exists(full)) Directory.CreateDirectory(full);
        if (!AkUnitySoundEngine.IsInitialized()) return AKRESULT.AK_NotInitialized;
        if (RegisteredBasePaths.Contains(full)) return AKRESULT.AK_Success;
        var result = AkUnitySoundEngine.AddBasePath(full);
        if (result == AKRESULT.AK_Success) RegisteredBasePaths.Add(full);
        return result;
    }

    public static void ResetRegisteredBasePaths()
    {
        RegisteredBasePaths.Clear();
    }

    public static LoadedSoundBank Load(string name, out AKRESULT result)
    {
        result = AkUnitySoundEngine.LoadBank(name, out uint id);
        if (result == AKRESULT.AK_Success) return new LoadedSoundBank(id, true);
        if (result == AKRESULT.AK_BankAlreadyLoaded) return new LoadedSoundBank(id, false);
        return null;
    }

    public void Dispose()
    {
        if (owned && AkUnitySoundEngine.IsInitialized())
            AkUnitySoundEngine.UnloadBank(id, IntPtr.Zero);
        owned = false;
    }
}
