using Microsoft.Win32;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace New7z.Core;

[Flags]
public enum ExplorerCommands
{
    // ExtractNamed is the persisted command bit for Smart Extract.
    None=0,Open=1,ExtractNamed=2,ExtractTo=4,ExtractHere=8,Test=16,
    Create=32,Create7z=64,CreateZip=128,CreateTar=256,Hash=512,All=511
}

public sealed record ExplorerPreferences(bool MenuEnabled=true,ExplorerCommands Commands=ExplorerCommands.All,bool AutoCloseOnSuccess=false,bool HideWindowsCompressMenu=false);

// MSIX and standalone Explorer handlers share the profile file; older handlers read the registry.
[SupportedOSPlatform("windows")]
public sealed class ExplorerPreferencesStore
{
    public const string RegistryPath=@"Software\New7z\Explorer";
    public const int CommandMask=1023;
    private static string FilePath=>Path.Combine(SharedShellStorage.Root,"explorer.json");
    private readonly RegistryKey hive;
    private readonly string path;
    private readonly bool useSharedFile,mirrorLegacy;
    public ExplorerPreferencesStore():this(false){}
    public ExplorerPreferencesStore(bool mirrorLegacy):this(Registry.CurrentUser,RegistryPath)
    {
        useSharedFile=true;this.mirrorLegacy=mirrorLegacy;
    }
    public ExplorerPreferencesStore(RegistryKey hive,string path){this.hive=hive;this.path=path;}

    public void Initialize()
    {
        if(!useSharedFile||File.Exists(FilePath))return;
        using var gate=SharedShellStorage.LockPreferences();
        if(!File.Exists(FilePath))WriteFile(ReadRegistry());
    }

    public ExplorerPreferences Read()
    {
        var values=(useSharedFile?ReadFile():null)??ReadRegistry();
        using var key=(!useSharedFile||mirrorLegacy)?hive.OpenSubKey(path):null;
        return ToPreferences(values,ReadValue(key,"HideWindowsCompressMenu",0)!=0);
    }

    private static ExplorerPreferences ToPreferences(ExplorerPreferencesFile data,bool hideWindowsMenu=false)
    {
        // 255 was "all commands" before the TAR command existed; expand it once.
        var commands=data.Commands==255&&data.CommandsVersion<2?511:data.Commands;
        return new(data.MenuEnabled!=0,(ExplorerCommands)(commands&CommandMask),data.AutoCloseOnSuccess!=0,hideWindowsMenu);
    }

    private static int ReadValue(RegistryKey? key,string name,int fallback)=>key?.GetValue(name) is int value?value:fallback;

    private ExplorerPreferencesFile ReadRegistry()
    {
        using var key=hive.OpenSubKey(path);
        var language=key?.GetValue("Language") as string;
        language=language?.ToLowerInvariant();
        return new(ReadValue(key,"MenuEnabled",1)==0?0:1,ReadValue(key,"Commands",511),
            ReadValue(key,"CommandsVersion",0),ReadValue(key,"AutoCloseOnSuccess",0)==0?0:1,language is "zh" or "en"?language:null);
    }

    public void Save(ExplorerPreferences value)
    {
        if(useSharedFile){Update(_=>value);return;}
        using var key=hive.CreateSubKey(path,true)??throw new IOException(Loc.T("无法保存资源管理器设置。", "Could not save Explorer settings."));
        WriteRegistryFields(key,FromPreferences(value,null));
        key.SetValue("HideWindowsCompressMenu",value.HideWindowsCompressMenu?1:0,RegistryValueKind.DWord);
    }

    // The lock covers reading the latest state and applying only the caller's changed fields.
    public ExplorerPreferences Update(Func<ExplorerPreferences,ExplorerPreferences> change)
    {
        if(!useSharedFile)
        {
            var registryValue=change(Read());Save(registryValue);return registryValue;
        }
        ExplorerPreferences updated;
        using(SharedShellStorage.LockPreferences())
        {
            var current=ReadFile()??ReadRegistry();
            using var key=mirrorLegacy?hive.OpenSubKey(path):null;
            updated=change(ToPreferences(current,ReadValue(key,"HideWindowsCompressMenu",0)!=0));
            var next=FromPreferences(updated,current.Language);
            WriteFile(next);
            MirrorRegistry(next);
        }
        NativeMethods.NotifyShellAssociationsChanged();
        return updated;
    }

    public static void SetLanguage(string language,bool mirrorLegacy=false)
    {
        if(language is not ("zh" or "en"))throw new ArgumentOutOfRangeException(nameof(language));
        var store=new ExplorerPreferencesStore(mirrorLegacy);
        using(SharedShellStorage.LockPreferences())
        {
            var current=ReadFile()??store.ReadRegistry();
            if(current.Language==language)
            {
                if(mirrorLegacy&&store.ReadRegistry()!=current)store.MirrorRegistry(current);
                return;
            }
            var next=current with{Language=language};
            WriteFile(next);
            store.MirrorRegistry(next);
        }
        NativeMethods.NotifyShellAssociationsChanged();
    }

    private static ExplorerPreferencesFile FromPreferences(ExplorerPreferences value,string? language)=>
        new(value.MenuEnabled?1:0,(int)value.Commands&CommandMask,2,value.AutoCloseOnSuccess?1:0,language);

    private static ExplorerPreferencesFile? ReadFile()
    {
        try
        {
            SharedShellStorage.EnsureNoReparse(FilePath);
            using var input=File.Open(FilePath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            if(input.Length>4096)return null;
            var data=JsonSerializer.Deserialize(input,ExplorerPreferencesJson.Default.ExplorerPreferencesFile);
            return data is {MenuEnabled:0 or 1,AutoCloseOnSuccess:0 or 1,Language:null or "zh" or "en"}?data:null;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException){return null;}
    }

    private static void WriteFile(ExplorerPreferencesFile value)
    {
        var target=FilePath;
        SharedShellStorage.EnsureNoReparse(target);
        var temporary=target+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using(var output=File.Open(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                JsonSerializer.Serialize(output,value,ExplorerPreferencesJson.Default.ExplorerPreferencesFile);
            File.Move(temporary,target,true);
        }
        finally{File.Delete(temporary);}
    }

    private void MirrorRegistry(ExplorerPreferencesFile value)
    {
        if(!mirrorLegacy)return;
        try
        {
            using var key=hive.CreateSubKey(path,true);
            if(key!=null)WriteRegistryFields(key,value);
        }
        catch(Exception ex) when(ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {System.Diagnostics.Trace.TraceWarning(ex.ToString());}
    }

    private static void WriteRegistryFields(RegistryKey key,ExplorerPreferencesFile value)
    {
        key.SetValue("Commands",value.Commands,RegistryValueKind.DWord);
        key.SetValue("CommandsVersion",value.CommandsVersion,RegistryValueKind.DWord);
        key.SetValue("AutoCloseOnSuccess",value.AutoCloseOnSuccess,RegistryValueKind.DWord);
        key.SetValue("MenuEnabled",value.MenuEnabled,RegistryValueKind.DWord);
        if(value.Language!=null)key.SetValue("Language",value.Language,RegistryValueKind.String);
    }
}

[JsonSourceGenerationOptions(DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ExplorerPreferencesFile))]
internal partial class ExplorerPreferencesJson:JsonSerializerContext;

internal sealed record ExplorerPreferencesFile(
    [property:JsonRequired]int MenuEnabled,[property:JsonRequired]int Commands,
    [property:JsonRequired]int CommandsVersion,[property:JsonRequired]int AutoCloseOnSuccess,string? Language);

// Blocks only the current user's Windows 11 "Compress to" shell command. The
// previous Blocked value is backed up so the user's registry state can be restored.
[SupportedOSPlatform("windows")]
public sealed class WindowsCompressMenuSettingsStore
{
    public const string BlockedRegistryPath=@"Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked";
    public const string CompressToClsid="{7AE6900F-6EB0-44A2-9CA1-DB2F7EF352AF}";
    // Prefix of the block entry value data. Its presence proves New7z wrote the entry,
    // so an orphaned entry can be removed even when the backup key was lost.
    private const string MarkerPrefix="New7z:";
    private const string BackupKeyName="WindowsCompressMenuBackup";
    private const string HadPreviousValueName="HadPreviousValue";
    private const string PreviousValueName="PreviousValue";
    private const string PreviousKindName="PreviousKind";
    private const string MarkerName="Marker";
    private readonly RegistryKey hive;
    private readonly string preferencesPath;
    private readonly string blockedPath;

    public WindowsCompressMenuSettingsStore():this(Registry.CurrentUser,ExplorerPreferencesStore.RegistryPath,BlockedRegistryPath){}
    public WindowsCompressMenuSettingsStore(RegistryKey hive,string preferencesPath,string blockedPath)
    {
        this.hive=hive;this.preferencesPath=preferencesPath;this.blockedPath=blockedPath;
    }

    // Returns false when a different tool changed the block-list value while New7z owned it;
    // that external value is kept instead of being overwritten during restore.
    public bool SetHidden(bool hidden)
    {
        var preferences=new ExplorerPreferencesStore(hive,preferencesPath);
        var current=preferences.Read();
        using var settings=hive.CreateSubKey(preferencesPath,true)??throw new IOException(Loc.T("无法保存 Windows 压缩菜单设置。", "Could not save the Windows compression menu setting."));
        var hasBackup=settings.GetSubKeyNames().Any(name=>string.Equals(name,BackupKeyName,StringComparison.OrdinalIgnoreCase));

        if(!hidden)
        {
            if(current.HideWindowsCompressMenu&&!hasBackup)
            {
                // The backup was lost; only a marker this application wrote may be removed,
                // otherwise a foreign block entry could be destroyed.
                if(!RemoveOwnMarker())throw new IOException(Loc.T("Windows 菜单的恢复信息缺失，且当前屏蔽项不是 New7z 写入的；为避免覆盖其他注册表设置，New7z 未修改该项。", "Restore information for the Windows menu is missing and the current block entry was not written by New7z; New7z left it unchanged to avoid overwriting other registry settings."));
                preferences.Save(current with{HideWindowsCompressMenu=false});
                NotifyExplorer();
                return true;
            }
            var restored=true;
            if(hasBackup)restored=RestorePreviousValue(settings);
            if(current.HideWindowsCompressMenu)preferences.Save(current with{HideWindowsCompressMenu=false});
            NotifyExplorer();
            return restored;
        }

        if(current.HideWindowsCompressMenu&&hasBackup)return true;
        // Without a backup the previous value is unknown; re-hiding would record the current
        // marker as the original value and make a later restore keep the menu hidden.
        if(!hasBackup&&current.HideWindowsCompressMenu)throw new IOException(Loc.T("Windows 菜单的恢复信息缺失；为避免覆盖其他注册表设置，New7z 未修改该项。", "Restore information for the Windows menu is missing; New7z left the entry unchanged to avoid overwriting other registry settings."));
        if(hasBackup)RestorePreviousValue(settings); // Recover an interrupted earlier update.

        using var blocked=hive.CreateSubKey(blockedPath,true)??throw new IOException(Loc.T("无法写入当前用户的 Windows Shell 设置。", "Could not write the current user's Windows Shell settings."));
        var existingName=blocked.GetValueNames().FirstOrDefault(name=>string.Equals(name,CompressToClsid,StringComparison.OrdinalIgnoreCase));
        var hadPreviousValue=existingName is not null;
        object? previousValue=null;
        RegistryValueKind? previousKind=null;
        if(hadPreviousValue)
        {
            previousValue=blocked.GetValue(existingName!,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
            previousKind=blocked.GetValueKind(existingName!);
        }

        var marker=MarkerPrefix+Guid.NewGuid().ToString("N");
        using(var backup=settings.CreateSubKey(BackupKeyName,true)??throw new IOException(Loc.T("无法备份 Windows Shell 设置。", "Could not back up the Windows Shell settings.")))
        {
            backup.SetValue(HadPreviousValueName,hadPreviousValue?1:0,RegistryValueKind.DWord);
            backup.SetValue(MarkerName,marker,RegistryValueKind.String);
            if(hadPreviousValue)
            {
                backup.SetValue(PreviousValueName,previousValue!,previousKind!.Value);
                backup.SetValue(PreviousKindName,(int)previousKind.Value,RegistryValueKind.DWord);
            }
        }

        try
        {
            blocked.SetValue(CompressToClsid,marker,RegistryValueKind.String);
            preferences.Save(current with{HideWindowsCompressMenu=true});
        }
        catch
        {
            RestorePreviousValue(settings);
            throw;
        }
        NotifyExplorer();
        return true;
    }

    private bool RemoveOwnMarker()
    {
        using var blocked=hive.OpenSubKey(blockedPath,true);
        if(blocked is null)return true;
        var name=blocked.GetValueNames().FirstOrDefault(candidate=>string.Equals(candidate,CompressToClsid,StringComparison.OrdinalIgnoreCase));
        if(name is null)return true;
        if(blocked.GetValueKind(name)!=RegistryValueKind.String||blocked.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames) is not string value||!value.StartsWith(MarkerPrefix,StringComparison.Ordinal))return false;
        blocked.DeleteValue(name,false);
        return true;
    }

    private bool RestorePreviousValue(RegistryKey settings)
    {
        string? marker;
        var restored=false;
        using(var backup=settings.OpenSubKey(BackupKeyName,false))
        {
            if(backup is null)return true;
            marker=backup.GetValue(MarkerName) as string;
            using var blocked=hive.OpenSubKey(blockedPath,true);
            if(marker is not null&&blocked is not null)
            {
                var name=blocked.GetValueNames().FirstOrDefault(candidate=>string.Equals(candidate,CompressToClsid,StringComparison.OrdinalIgnoreCase));
                var currentValue=name is null?null:blocked.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
                var currentKind=name is null?(RegistryValueKind?)null:blocked.GetValueKind(name);
                if(name is not null&&currentKind==RegistryValueKind.String&&string.Equals(currentValue as string,marker,StringComparison.Ordinal))
                {
                    var hadPrevious=backup.GetValue(HadPreviousValueName) is int value&&value!=0;
                    if(hadPrevious)
                    {
                        var previous=backup.GetValue(PreviousValueName,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
                        var kind=(RegistryValueKind)(backup.GetValue(PreviousKindName) is int rawKind?rawKind:(int)RegistryValueKind.String);
                        if(previous is not null)blocked.SetValue(CompressToClsid,previous,kind);
                    }
                    else blocked.DeleteValue(CompressToClsid,false);
                    restored=true;
                }
            }
        }
        settings.DeleteSubKeyTree(BackupKeyName,false);
        return restored;
    }

    private static void NotifyExplorer()=>NativeMethods.NotifyShellAssociationsChanged();
}
