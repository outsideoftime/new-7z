using New7z.Core;
using System.ComponentModel;

namespace New7z.App;
public sealed class ArchiveRow:INotifyPropertyChanged
{
    public ArchiveEntry Entry {get;}
    private bool isSelected;
    private Microsoft.UI.Xaml.Media.ImageSource? thumbnail;
    private Microsoft.UI.Xaml.Media.ImageSource? systemIcon;
    public bool UseSystemIcons {get;}
    public event PropertyChangedEventHandler? PropertyChanged;
    public ArchiveRow(ArchiveEntry entry,bool useSystemIcons=true){Entry=entry;UseSystemIcons=useSystemIcons;}
    public bool IsSelected
    {
        get=>isSelected;
        set{if(isSelected==value)return;isSelected=value;PropertyChanged?.Invoke(this,new(nameof(IsSelected)));}
    }
    public Microsoft.UI.Xaml.Media.ImageSource? Thumbnail
    {
        get=>thumbnail;
        set{if(ReferenceEquals(thumbnail,value))return;thumbnail=value;Changed(nameof(Thumbnail));Changed(nameof(ThumbnailVisibility));Changed(nameof(GridFallbackIconVisibility));}
    }
    public Microsoft.UI.Xaml.Media.ImageSource? SystemIcon
    {
        get=>systemIcon;
        set{if(ReferenceEquals(systemIcon,value))return;systemIcon=value;Changed(nameof(SystemIcon));Changed(nameof(Icon));Changed(nameof(FileIconVisibility));Changed(nameof(FolderIconVisibility));Changed(nameof(GridFallbackIconVisibility));}
    }
    private void Changed(string name)=>PropertyChanged?.Invoke(this,new(name));
    public bool ThumbnailLoadStarted {get;set;}
    public Microsoft.UI.Xaml.Visibility ThumbnailVisibility=>Thumbnail==null?Microsoft.UI.Xaml.Visibility.Collapsed:Microsoft.UI.Xaml.Visibility.Visible;
    public Microsoft.UI.Xaml.Visibility GridFallbackIconVisibility=>Entry.IsDirectory?SystemIcon==null?Microsoft.UI.Xaml.Visibility.Collapsed:Microsoft.UI.Xaml.Visibility.Visible:Entry.IsImage&&Thumbnail!=null?Microsoft.UI.Xaml.Visibility.Collapsed:Microsoft.UI.Xaml.Visibility.Visible;
    public string Name=>Entry.Name;
    public string FullPath=>Entry.NormalizedPath;
    public string SizeText=>Entry.SizeText;
    public string PackedSizeText=>Entry.PackedSizeText;
    public string ModifiedText=>Entry.ModifiedText;
    public string CreatedText=>TimeText(Entry.CreatedFileTime);
    public string AccessedText=>TimeText(Entry.AccessedFileTime);
    public string AttributesText=>AttributeText(Entry.Attributes,Entry.IsDirectory);
    public string EncryptedText=>Entry.Encrypted?Loc.T("是","Yes"):Loc.T("否","No");
    public string CommentText=>Display(Entry.ItemComment);
    public string CrcText=>uint.TryParse(Entry.Crc,out var crc)?crc.ToString("X8"):Display(Entry.Crc);
    public string MethodText=>Display(Entry.Method);
    public string CharacteristicsText=>Display(Entry.Characteristics);
    public string HostOSText=>Display(Entry.HostOS);
    public string VersionText=>Display(Entry.Version);
    public string VolumeIndexText=>Display(Entry.VolumeIndex);
    public string OffsetText=>Display(Entry.Offset);
    public string FolderCountText=>Entry.IsDirectory?Display(Entry.FolderCount):"—";
    public string FileCountText=>Entry.IsDirectory?Display(Entry.FileCount):"—";
    private static string Display(string? value)=>string.IsNullOrWhiteSpace(value)?"—":value;
    private static string TimeText(long value)=>value is >0 and <=2650467743999999999?DateTime.FromFileTimeUtc(value).ToLocalTime().ToString("yyyy/MM/dd HH:mm"):"—";
    private static string AttributeText(string? value,bool isDirectory)
    {
        if(!uint.TryParse(value,out var flags))return isDirectory?Loc.T("文件夹","Folder"):"—";
        var result="";
        if((flags&1)!=0)result+="R";if((flags&2)!=0)result+="H";if((flags&4)!=0)result+="S";if((flags&16)!=0)result+="D";if((flags&32)!=0)result+="A";if((flags&2048)!=0)result+="C";if((flags&4096)!=0)result+="E";if((flags&256)!=0)result+="T";
        return result.Length==0?(isDirectory?"D":"—"):result;
    }
    public Microsoft.UI.Xaml.Media.ImageSource? Icon=>SystemIcon??(Entry.IsDirectory?null:FileTypeIcons.For(Entry));
    public Microsoft.UI.Xaml.Visibility FileIconVisibility=>Entry.IsDirectory?SystemIcon==null?Microsoft.UI.Xaml.Visibility.Collapsed:Microsoft.UI.Xaml.Visibility.Visible:Microsoft.UI.Xaml.Visibility.Visible;
    public Microsoft.UI.Xaml.Visibility FolderIconVisibility=>Entry.IsDirectory&&SystemIcon==null?Microsoft.UI.Xaml.Visibility.Visible:Microsoft.UI.Xaml.Visibility.Collapsed;
    public string Glyph=>Entry.IsDirectory?"\uE8B7":Entry.IsImage?"\uEB9F":Entry.IsText?"\uE8A5":"\uE7C3";
}
public sealed class ArchiveJob(string title,string destination)
{
    public string Title {get;}=title;
    public string Destination {get;}=destination;
    public CancellationTokenSource Cancellation {get;}=new();
    private string status="";
    private double percent;
    private bool active=true;
    private bool cancelable=true;
    private string currentItem="";
    public string Status {get=>status;set{status=value;Changed();}}
    public double Percent {get=>percent;set{percent=value;Changed();}}
    public string PercentText=>$"{percent:0}%";
    public string CurrentItem {get=>currentItem;set{currentItem=value;Changed();}}
    public bool Active {get=>active;set{active=value;Changed();}}
    public bool CanCancel=>active&&cancelable;
    public bool Cancelable {get=>cancelable;set{cancelable=value;Changed();}}
    public Action? Retry {get;set;}
    public bool Succeeded {get;set;}
    public bool Cancelled {get;set;}
    public bool Indeterminate {get;private set;}=true;
    private readonly TransferTracker transfer=new();
    public string TransferText
    {
        get
        {
            if(transfer.BytesPerSecond<=0)return "";
            var speed=ByteSize.Format((ulong)transfer.BytesPerSecond)+"/s";
            if(transfer.Remaining is not { } remaining)return speed;
            return speed+Loc.T(" · 剩余 "," · remaining ")+$"{(int)remaining.TotalHours:00}:{remaining.Minutes:00}:{remaining.Seconds:00}";
        }
    }
    public void Report(EngineProgress progress,TimeSpan elapsed)
    {
        if(progress.CurrentItem is {Length:>0})currentItem=progress.CurrentItem;
        Indeterminate=progress.Total==0;
        if(progress.Total>0)percent=Math.Clamp(progress.Completed*100.0/progress.Total,0,100);
        transfer.Update(progress,elapsed);Changed();
    }
    public event Action<ArchiveJob>? Updated;
    private void Changed()=>Updated?.Invoke(this);
}
public sealed record CompressionChoice(string Value,string Display){public override string ToString()=>Display;}
public static class CompressionOptions
{
    public static IReadOnlyList<CompressionChoice> For(string format)
    {
        var recommended=CompressionMethods.Default(format);
        return CompressionMethods.For(format).Select(value=>new CompressionChoice(value,value switch
        {
            "Copy"=>Loc.T("存储（不压缩）","Store (no compression)"),
            _ when value==recommended=>Loc.T(value+"（推荐）",value+" (recommended)"),
            _=>value
        })).ToArray();
    }
    public static string Default(UserSettings settings,string format)=>format switch
    {
        "zip"=>CompressionMethods.Normalize("zip",settings.DefaultZipMethod)??CompressionMethods.Default("zip"),
        "7z"=>CompressionMethods.Normalize("7z",settings.Default7zMethod)??CompressionMethods.Default("7z"),
        _=>""
    };
}
