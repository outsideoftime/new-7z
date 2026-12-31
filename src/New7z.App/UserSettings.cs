using System.Text.Json;
using System.Text.Json.Nodes;
using New7z.Core;

namespace New7z.App;

public enum ArchiveEntryOpenMode
{
    Preview,
    SystemApp,
    PreviewOrSystemApp
}

public sealed class UserSettings
{
    public string Theme {get;set;}="system";
    public string Language {get;set;}="system";
    public string? IconPath {get;set;}
    public bool UseSystemArchiveEntryIcons {get;set;}=true;
    public string FormatIconTheme {get;set;}="default";
    public string DefaultFormat {get;set;}="7z";
    public string Default7zMethod {get;set;}="LZMA2";
    public string DefaultZipMethod {get;set;}="Deflate";
    public bool RecycleArchiveAfterExtraction {get;set;}
    public Dictionary<string,string> FormatIcons {get;set;}=[];
    public string DoubleClickAction {get;set;}="open";
    public bool OpenArchiveEntryWithSystemAppOnDoubleClick {get;set;}
    public ArchiveEntryOpenMode? ArchiveEntryDoubleClickMode {get;set;}
    public bool ShowRecent {get;set;}=true;
    public int VisibleColumns {get;set;}=ColumnSize|ColumnPacked|ColumnModified;
    public string ArchiveViewMode {get;set;}="list";
    public int ArchiveGridItemSize {get;set;}=192;
    public int WindowWidth {get;set;}
    public int WindowHeight {get;set;}
    public bool WindowMaximized {get;set;}
    public bool PaneExpanded {get;set;}=true;
    public const int ColumnSize=1,ColumnPacked=2,ColumnModified=4,ColumnCreated=8,ColumnAccessed=16,ColumnAttributes=32,ColumnEncrypted=64,ColumnComment=128,ColumnCrc=256,ColumnMethod=512,ColumnCharacteristics=1024,ColumnHostOS=2048,ColumnVersion=4096,ColumnVolumeIndex=8192,ColumnOffset=16384,ColumnFolders=32768,ColumnFiles=65536;
    public const int MinWindowWidth=900,MinWindowHeight=600;
    public bool AutoCheckUpdates {get;set;}=true;
    public int UpdateCheckIntervalMinutes {get;set;}=1440;
    public DateTime LastUpdateCheckUtc {get;set;}
    public List<string> Recent {get;set;}=[];
    public static string Folder=>AppDataStorage.Folder;
    public static readonly int[] UpdateIntervals=[15,60,360,1440,10080];
    private string? storageFolder,baseline;
    private string StorageFolder=>storageFolder??Folder;
    public static string NormalizeFormat(string? value)=>value?.ToLowerInvariant() switch{"zip"=>"zip","tar"=>"tar","zst"=>"zst","lz4"=>"lz4",_=>"7z"};

    public static UserSettings Load()=>Load(Folder);
    internal static UserSettings Load(string folder)
    {
        UserSettings value;
        try{value=JsonSerializer.Deserialize(File.ReadAllText(Path.Combine(folder,"settings.json")),AppJsonContext.Default.UserSettings)??new();}
        catch{value=new();}
        value.storageFolder=folder;value.FormatIcons??=[];value.Recent??=[];
        value.FormatIconTheme=value.FormatIconTheme=="animals"?"animals":"default";
        value.DefaultFormat=NormalizeFormat(value.DefaultFormat);
        value.Default7zMethod=CompressionMethods.Normalize("7z",value.Default7zMethod)??CompressionMethods.Default("7z");
        value.DefaultZipMethod=CompressionMethods.Normalize("zip",value.DefaultZipMethod)??CompressionMethods.Default("zip");
        value.DoubleClickAction=NormalizeDoubleClick(value.DoubleClickAction);
        value.VisibleColumns=NormalizeColumns(value.VisibleColumns);
        value.ArchiveViewMode=NormalizeArchiveViewMode(value.ArchiveViewMode);
        value.ArchiveGridItemSize=NormalizeArchiveGridItemSize(value.ArchiveGridItemSize);
        if(!UpdateIntervals.Contains(value.UpdateCheckIntervalMinutes))value.UpdateCheckIntervalMinutes=1440;
        value.baseline=Serialize(value);return value;
    }
    private static string Serialize(UserSettings value)=>JsonSerializer.Serialize(value,AppJsonContext.Default.UserSettings);
    private static JsonObject Document(UserSettings value)=>JsonNode.Parse(Serialize(value))!.AsObject();

    // OS file-sharing locks coordinate all app processes and are released after a crash.
    private static FileStream Lock(string folder)
    {
        Directory.CreateDirectory(folder);var deadline=Environment.TickCount64+5000;
        while(true)
        {
            try{return new FileStream(Path.Combine(folder,"settings.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
            catch(IOException) when(Environment.TickCount64<deadline){Thread.Sleep(20);}
        }
    }
    public void Save()
    {
        using var gate=Lock(StorageFolder);
        var current=Load(StorageFolder);var latest=Document(current);var local=Document(this);
        var before=JsonNode.Parse(baseline??Serialize(new UserSettings()))!.AsObject();
        foreach(var property in local)
        {
            if(property.Key is nameof(FormatIcons) or nameof(Recent))continue;
            if(!JsonNode.DeepEquals(property.Value,before[property.Key]))latest[property.Key]=property.Value?.DeepClone();
        }
        var icons=latest[nameof(FormatIcons)]!.AsObject();var oldIcons=before[nameof(FormatIcons)]!.AsObject();var newIcons=local[nameof(FormatIcons)]!.AsObject();
        foreach(var key in oldIcons.Select(p=>p.Key).Concat(newIcons.Select(p=>p.Key)).Distinct(StringComparer.Ordinal))
            if(!JsonNode.DeepEquals(oldIcons[key],newIcons[key]))
            {
                if(newIcons.ContainsKey(key))icons[key]=newIcons[key]?.DeepClone();else icons.Remove(key);
            }
        if(!JsonNode.DeepEquals(local[nameof(Recent)],before[nameof(Recent)]))
        {
            var oldRecent=before[nameof(Recent)]!.AsArray().Select(n=>n!.GetValue<string>()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var removed=oldRecent.Except(Recent,StringComparer.OrdinalIgnoreCase).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var merged=Recent.Concat(current.Recent.Where(p=>!oldRecent.Contains(p))).Where(p=>!removed.Contains(p)).Distinct(StringComparer.OrdinalIgnoreCase).Take(20);
            latest[nameof(Recent)]=new JsonArray(merged.Select(p=>(JsonNode?)JsonValue.Create(p)).ToArray());
        }
        Write(StorageFolder,latest);
        Adopt(JsonSerializer.Deserialize(latest.ToJsonString(),AppJsonContext.Default.UserSettings)!);
    }
    private static void Write(string folder,JsonObject document)
    {
        var target=Path.Combine(folder,"settings.json");var temporary=target+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllText(temporary,document.ToJsonString());File.Move(temporary,target,true);}
        finally{if(File.Exists(temporary))File.Delete(temporary);}
    }
    private void Adopt(UserSettings value)
    {
        Theme=value.Theme;Language=value.Language;IconPath=value.IconPath;UseSystemArchiveEntryIcons=value.UseSystemArchiveEntryIcons;FormatIconTheme=value.FormatIconTheme;
        DefaultFormat=value.DefaultFormat;Default7zMethod=value.Default7zMethod;DefaultZipMethod=value.DefaultZipMethod;
        RecycleArchiveAfterExtraction=value.RecycleArchiveAfterExtraction;
        DoubleClickAction=value.DoubleClickAction;OpenArchiveEntryWithSystemAppOnDoubleClick=value.OpenArchiveEntryWithSystemAppOnDoubleClick;
        ArchiveEntryDoubleClickMode=value.ArchiveEntryDoubleClickMode;
        VisibleColumns=value.VisibleColumns;ArchiveViewMode=value.ArchiveViewMode;ArchiveGridItemSize=value.ArchiveGridItemSize;ShowRecent=value.ShowRecent;
        WindowWidth=value.WindowWidth;WindowHeight=value.WindowHeight;WindowMaximized=value.WindowMaximized;PaneExpanded=value.PaneExpanded;
        FormatIcons=value.FormatIcons;Recent=value.Recent;AutoCheckUpdates=value.AutoCheckUpdates;
        UpdateCheckIntervalMinutes=value.UpdateCheckIntervalMinutes;LastUpdateCheckUtc=value.LastUpdateCheckUtc;
        baseline=Serialize(this);
    }
    public static string NormalizeDoubleClick(string? value)=>string.Equals(value,"smart-extract",StringComparison.OrdinalIgnoreCase)?"smart-extract":"open";
    public ArchiveEntryOpenMode GetArchiveEntryDoubleClickMode()=>ArchiveEntryDoubleClickMode switch
    {
        ArchiveEntryOpenMode.Preview=>ArchiveEntryOpenMode.Preview,
        ArchiveEntryOpenMode.SystemApp=>ArchiveEntryOpenMode.SystemApp,
        ArchiveEntryOpenMode.PreviewOrSystemApp=>ArchiveEntryOpenMode.PreviewOrSystemApp,
        _=>OpenArchiveEntryWithSystemAppOnDoubleClick?ArchiveEntryOpenMode.SystemApp:ArchiveEntryOpenMode.Preview
    };
    public static string NormalizeArchiveViewMode(string? value)=>string.Equals(value,"grid",StringComparison.OrdinalIgnoreCase)?"grid":"list";
    public static int NormalizeArchiveGridItemSize(int value)=>Math.Clamp(value,144,320);
    public static int NormalizeColumns(int value)=>value&(ColumnSize|ColumnPacked|ColumnModified|ColumnCreated|ColumnAccessed|ColumnAttributes|ColumnEncrypted|ColumnComment|ColumnCrc|ColumnMethod|ColumnCharacteristics|ColumnHostOS|ColumnVersion|ColumnVolumeIndex|ColumnOffset|ColumnFolders|ColumnFiles);
    public bool ShowsColumn(int bit)=>(NormalizeColumns(VisibleColumns)&bit)!=0;
    public static (int Width,int Height)? FitWindow(int width,int height,int maxWidth,int maxHeight)
    {
        if(width<MinWindowWidth||height<MinWindowHeight)return null;
        return (Math.Min(width,Math.Max(MinWindowWidth,maxWidth)),Math.Min(height,Math.Max(MinWindowHeight,maxHeight)));
    }
    // Explorer double-click launches the exe with the file path. Right-click open and in-app commands use other launches.
    public static string[]? SmartExtractLaunch(IReadOnlyList<string> args,string? setting,Func<string,bool> exists)
    {
        if(NormalizeDoubleClick(setting)!="smart-extract"||args.Count==0||args[0].StartsWith('-'))return null;
        var archives=args.Where(path=>ArchiveFormats.MatchesPath(path)&&exists(path)).ToArray();
        return archives.Length==0?null:archives;
    }
    internal bool TryReserveUpdateCheck(DateTime now,bool manual)
    {
        using var gate=Lock(StorageFolder);var latest=Load(StorageFolder);
        var due=latest.LastUpdateCheckUtc==default||now<latest.LastUpdateCheckUtc||now-latest.LastUpdateCheckUtc>=TimeSpan.FromMinutes(latest.UpdateCheckIntervalMinutes);
        if(!manual&&(!latest.AutoCheckUpdates||!due)){Adopt(latest);return false;}
        latest.LastUpdateCheckUtc=now;Write(StorageFolder,Document(latest));Adopt(latest);return true;
    }
}
