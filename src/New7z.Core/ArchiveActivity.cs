namespace New7z.Core;

// Shared readers represent work; an exclusive writer represents installation.
// File handles are released by Windows even if a process terminates unexpectedly.
public static class ArchiveActivity
{
    public static string LockPath=>Path.Combine(SharedShellStorage.LegacyFolder,"activity.lock");
    private static string SharedLockPath=>Path.Combine(SharedShellStorage.Root,"activity.lock");
    public static IDisposable BeginTask()
    {
        try{return OpenBoth(FileShare.ReadWrite);}
        catch(IOException ex){throw Busy(ex);}
    }
    internal static IDisposable BeginTask(string path)
    {
        try{return Open(path,FileShare.ReadWrite);}
        catch(IOException ex){throw Busy(ex);}
    }
    public static IDisposable? TryBeginInstall()
    {
        try{return OpenBoth(FileShare.None);}
        catch(IOException){return null;}
    }
    internal static IDisposable? TryBeginInstall(string path)
    {
        try{return Open(path,FileShare.None);}
        catch(IOException){return null;}
    }

    private static IOException Busy(IOException error)=>new(Loc.T("New7z 正在安装更新，请稍后重试任务。","New7z is installing an update. Try the task again afterwards."),error);

    private static FileStream Open(string path,FileShare share)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return File.Open(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,share);
    }

    private static IDisposable OpenBoth(FileShare share)
    {
        // The standalone installer and older runtimes still use the AppData lock.
        // Also lock the profile file so that MSIX redirection cannot hide a running task.
        var legacy=Open(LockPath,share);
        try
        {
            if(OperatingSystem.IsWindows())SharedShellStorage.EnsureNoReparse(SharedLockPath);
            return new ActivityLease(legacy,Open(SharedLockPath,share));
        }
        catch{legacy.Dispose();throw;}
    }

    private sealed class ActivityLease(FileStream legacy,FileStream shared):IDisposable
    {
        public void Dispose()
        {
            try{shared.Dispose();}
            finally{legacy.Dispose();}
        }
    }
}
