using New7z.Core;
#if STORE_PACKAGE
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
#endif

namespace New7z.App;

internal static class AppDataStorage
{
#if STORE_PACKAGE
    private static readonly Lazy<string> StoreFolder=new(OpenStoreFolder);
    internal static string Folder=>StoreFolder.Value;
    internal static Exception? MigrationError {get;private set;}

    private static string OpenStoreFolder()
    {
        try
        {
            var packageState=GetPackageCache();
            var target=Path.Combine(packageState,"New7z");
            if(Directory.Exists(target))return target;

            // The package cache can contain data written while an older build was virtualized.
            // The logical legacy folder also gives the packaged process its normal merged view.
            var legacyFolders=new[]
            {
                Path.Combine(packageState,"Local","New7z"),
                SharedShellStorage.LegacyFolder
            };
            Migrate(target,legacyFolders);
            return target;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or COMException or InvalidOperationException)
        {
            // Keep the last working route available. The next process can retry the migration.
            MigrationError=ex;
            return SharedShellStorage.LegacyFolder;
        }
    }

    private static string GetPackageCache()
    {
        try{return Microsoft.Windows.Storage.ApplicationData.GetDefault().LocalCacheFolder.Path;}
        catch(Exception ex) when(ex is COMException or InvalidOperationException)
        {
            // The detached Explorer launcher may start this executable without ambient identity.
            var fullName=Path.GetFileName(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory));
            var family=new StringBuilder(256);var length=(uint)family.Capacity;
            if(PackageFamilyNameFromFullName(fullName,ref length,family)!=0)throw;
            return Microsoft.Windows.Storage.ApplicationData.GetForPackageFamily(family.ToString()).LocalCacheFolder.Path;
        }
    }

    [DllImport("kernel32.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
    private static extern int PackageFamilyNameFromFullName(string packageFullName,ref uint packageFamilyNameLength,StringBuilder packageFamilyName);

    private static void Migrate(string target,string[] sources)
    {
        var staging=target+".migration-"+Guid.NewGuid().ToString("N");
        SharedShellStorage.EnsureNoReparse(staging);
        Directory.CreateDirectory(staging);
        try
        {
            foreach(var name in new[]{"passwords.dat","error.log"})
                CopyFirst(sources,name,staging);
            CopyTasks(sources,staging);
            CopySettings(sources,staging,target);
            // A complete same-volume rename publishes the whole snapshot. A simultaneous launch may win.
            try{Directory.Move(staging,target);}
            catch(IOException) when(Directory.Exists(target)){}
        }
        finally
        {
            if(Directory.Exists(staging))Directory.Delete(staging,true);
        }
    }

    private static bool CopyFirst(IEnumerable<string> sources,string name,string target)
    {
        foreach(var source in sources)
        {
            var file=Path.Combine(source,name);
            if(!File.Exists(file))continue;
            SharedShellStorage.EnsureNoReparse(file);
            File.Copy(file,Path.Combine(target,name));
            return true;
        }
        return false;
    }

    private static void CopyTasks(IEnumerable<string> sources,string staging)
    {
        var destination=Path.Combine(staging,"Tasks");
        foreach(var source in sources)
        {
            var folder=Path.Combine(source,"Tasks");
            if(!Directory.Exists(folder))continue;
            SharedShellStorage.EnsureNoReparse(folder);
            Directory.CreateDirectory(destination);
            foreach(var path in Directory.EnumerateFiles(folder,"*.json"))
            {
                var target=Path.Combine(destination,Path.GetFileName(path));
                if(File.Exists(target))continue;
                SharedShellStorage.EnsureNoReparse(path);
                File.Copy(path,target);
            }
        }
    }

    private static void CopySettings(string[] sources,string staging,string target)
    {
        const string settingsName="settings.json";
        if(!CopyFirst(sources,settingsName,staging))return;
        var settingsPath=Path.Combine(staging,settingsName);
        JsonObject? values;
        try{values=JsonNode.Parse(File.ReadAllText(settingsPath)) as JsonObject;}
        catch(JsonException){return;}
        if(values==null)return;
        UpdateIcon(values,"IconPath");
        if(values["FormatIcons"] is JsonObject icons)
            foreach(var key in icons.Select(icon=>icon.Key).ToArray())UpdateIcon(icons,key);
        File.WriteAllText(settingsPath,values.ToJsonString());

        void UpdateIcon(JsonObject owner,string key)
        {
            if(owner[key] is not JsonValue value||!value.TryGetValue<string>(out var path)||string.IsNullOrEmpty(path)||!Path.IsPathFullyQualified(path))return;
            var name=Path.GetFileName(path);
            if(!name.StartsWith("custom-",StringComparison.OrdinalIgnoreCase)||!name.EndsWith(".png",StringComparison.OrdinalIgnoreCase)
                ||!sources.Contains(Path.GetDirectoryName(path),StringComparer.OrdinalIgnoreCase))return;
            if(File.Exists(Path.Combine(staging,name))||CopyFirst(sources,name,staging))owner[key]=Path.Combine(target,name);
        }
    }
#else
    internal static string Folder=>SharedShellStorage.LegacyFolder;
    internal static Exception? MigrationError=>null;
#endif
}
