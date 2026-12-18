using System.Runtime.Versioning;

namespace New7z.Core;

public static class SharedShellStorage
{
    public static string LegacyFolder=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"New7z");
    public static string Root
    {
        get
        {
            var profile=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if(!Path.IsPathFullyQualified(profile))
                throw new IOException(Loc.T("无法定位当前用户的个人目录。","Could not locate the current user profile folder."));
            return Path.Combine(profile,".new7z-shared");
        }
    }
    public static string RequestsFolder=>Path.Combine(Root,"Requests");
    public static string TempFolder=>Path.Combine(Root,"Temp");

    [SupportedOSPlatform("windows")]
    public static void EnsureNoReparse(string path)=>NativeArchiveEngine.EnsureNoReparse(path);

    [SupportedOSPlatform("windows")]
    internal static FileStream LockPreferences()
    {
        EnsureNoReparse(Root);
        Directory.CreateDirectory(Root);
        var path=Path.Combine(Root,"explorer.lock");
        EnsureNoReparse(path);
        var deadline=Environment.TickCount64+5000;
        while(true)
        {
            try{return File.Open(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
            catch(IOException) when(Environment.TickCount64<deadline){Thread.Sleep(20);}
        }
    }
}
