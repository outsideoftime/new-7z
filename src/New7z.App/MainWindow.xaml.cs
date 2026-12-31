using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using New7z.Core;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;
using WinRT.Interop;
using static New7z.Core.Loc;

namespace New7z.App;

public sealed partial class MainWindow:Window
{
    private readonly ArchiveEngine engine=new(browseCompressedTar:true);
    private readonly UserSettings settings;
    private readonly SemaphoreSlim queue=new(1,1);
    private readonly ObservableCollection<ArchiveJob> jobs=[];
    private IReadOnlyList<ArchiveEntry> entries=[];
    private string? archive,password;
    private string folder="",query="",page="home";
    private string? settingsCategory;
    private long homeVersion;
    private ListView? fileList;
    private MenuFlyout? rowContextMenu;
    private TextBlock? countLabel;
    private TextBox? searchBox;
    private bool initialized;
    private CancellationTokenSource? openCancellation;
    private long openVersion;
    private ArchiveEngine.ArchiveDragData? dragData;
    private string? dragTemp;
    private ArchiveJob? dragJob;
    private StackPanel? sharedTaskHost;
    private Border? tasksEmptyCard;
    private Button? clearTaskHistoryButton;
    private bool sharedHasEnded;
    private DispatcherTimer? taskRefreshTimer;
    private readonly List<(ArchiveJob Job,Action<ArchiveJob> Handler)> taskSubscriptions=[];
    private readonly List<string> startupFiles=[];
    private nint Hwnd=>WindowNative.GetWindowHandle(this);
    private static SolidColorBrush Secondary=>new(Colors.Gray);
    private static readonly string[] ThemeCodes=["system","light","dark"];
    private static readonly string[] LanguageCodes=["system","zh","en"];
    private static readonly string[] FormatNames=["7z","zip","rar","tar","gz","bz2","xz","iso"];
    private static readonly string EngineVersionLabel=ReadEngineVersionLabel();
    public MainWindow(string? startupArchive=null,UserSettings? startupSettings=null)
    {
        settings=startupSettings??UserSettings.Load();
        Loc.Language=Loc.Resolve(settings.Language);
        InitializeComponent();Title="New7z";ExtendsContentIntoTitleBar=true;SetTitleBar(TitleBar);
        EngineVersionText.Text=EngineVersionLabel;
        PlaceInitialWindow();Navigation.IsPaneOpen=settings.PaneExpanded;
        AppWindow.Closing+=OnClosing;
        initialized=true;Root.ActualThemeChanged+=(_,_)=>WindowAppearance.ApplyCaptionButtons(AppWindow,Root.ActualTheme);
        ApplyLanguage();ApplyTheme();ApplyIcon();ShowHome();
        WindowAppearance.ApplyIconsOnLoad(this,Root);
        Root.AllowDrop=true;Root.DragOver+=(_,e)=>UpdateDragOver(e);Root.Drop+=FilesDropped;
        Root.Loaded+=async(_,_)=>{
            ApplyLanguage();
            AppWindow.Changed+=(_,e)=>{if(e.DidSizeChange||e.DidPresenterChange)ScheduleRememberWindow();};
            var launchArgs=Environment.GetCommandLineArgs().Skip(1).ToArray();
            if(launchArgs.Length==2&&launchArgs[0]=="--measure-startup")
            {
                var started=Process.GetCurrentProcess().StartTime.ToUniversalTime();
                var loadedMs=(DateTime.UtcNow-started).TotalMilliseconds;
                EventHandler<object>? firstFrame=null;
                firstFrame=(_,_)=>{
                    CompositionTarget.Rendering-=firstFrame;
                    var report=new Dictionary<string,string>{{"LoadedMilliseconds",loadedMs.ToString("F1",System.Globalization.CultureInfo.InvariantCulture)},{"FirstRenderingMilliseconds",(DateTime.UtcNow-started).TotalMilliseconds.ToString("F1",System.Globalization.CultureInfo.InvariantCulture)}};
                    File.WriteAllText(launchArgs[1],System.Text.Json.JsonSerializer.Serialize(report,AppJsonContext.Default.DictionaryStringString));
                };
                CompositionTarget.Rendering+=firstFrame;return;
            }
            if(launchArgs.Length==3&&launchArgs[0]=="--verify-ui"){await VerifyUiAsync(launchArgs[1],launchArgs[2]);return;}
            if(launchArgs.Length==3&&launchArgs[0]=="--verify-drag-ui"){await PrepareDragVerificationAsync(launchArgs[1],launchArgs[2]);return;}
            if(launchArgs.Length==3&&launchArgs[0]=="--verify-drag-text"){await PrepareDragVerificationAsync(launchArgs[1],launchArgs[2],true);return;}
            if(launchArgs.Length==3&&launchArgs[0]=="--verify-copy"){await VerifyCopyAsync(launchArgs[1],launchArgs[2]);return;}
            if(launchArgs.Length==3&&launchArgs[0]=="--show-row-menu"){await ShowRowMenuForCaptureAsync(launchArgs[1],launchArgs[2]);return;}
            _=Task.Run(CleanupTempCaches);
            _=Task.Run(()=>{try{SaveExplorerLanguage();}catch{}});
            ShowPendingIntegrationError();
            if(AppDataStorage.MigrationError is { } migrationError)
                Notify(T("暂时无法迁移旧版设置，本次继续使用旧数据。","Settings migration could not finish. This session is using the previous data.")+" "+migrationError.Message,InfoBarSeverity.Warning);
            if(!AppEnvironment.IsPackaged)
            {
                var iconTheme=settings.FormatIconTheme;var customIcons=new Dictionary<string,string>(settings.FormatIcons);
                _=Task.Run(async()=>{try{await ExplorerIcons.ApplyAsync(iconTheme,customIcons);}catch{}});
            }
            var arg=startupArchive??launchArgs.FirstOrDefault(File.Exists);if(arg!=null)await OpenArchiveAsync(arg);
            StartAutomaticUpdates();
        };
    }
    private void PlaceInitialWindow()
    {
        var dpi=GetDpiForWindow(Hwnd);var scale=dpi>0?dpi/96d:1d;
        var area=DisplayArea.GetFromWindowId(AppWindow.Id,DisplayAreaFallback.Primary).WorkArea;
        var rememberWindow=!IsAutomationLaunch();
        var dip=rememberWindow?UserSettings.FitWindow(settings.WindowWidth,settings.WindowHeight,(int)((area.Width-32)/scale),(int)((area.Height-32)/scale)):null;
        var width=Math.Min((int)Math.Round((dip?.Width??1240)*scale),area.Width-32);
        var height=Math.Min((int)Math.Round((dip?.Height??820)*scale),area.Height-32);
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(area.X+(area.Width-width)/2,area.Y+(area.Height-height)/2,width,height));
        if(rememberWindow&&settings.WindowMaximized&&AppWindow.Presenter is OverlappedPresenter presenter)presenter.Maximize();
    }
    [DllImport("user32.dll",ExactSpelling=true)] private static extern uint GetDpiForWindow(nint hwnd);
    private static void CleanupTempCaches()
    {
        foreach(var directory in new[]{SharedShellStorage.TempFolder,System.IO.Path.GetTempPath()})
        {
            try
            {
                var root=System.IO.Path.GetFullPath(directory);
                SharedShellStorage.EnsureNoReparse(root);
                if(!Directory.Exists(root))continue;
                foreach(var path in Directory.EnumerateDirectories(root,"New7z-*"))
                {
                    var name=System.IO.Path.GetFileName(path);
                    // A copied file must stay readable for later pastes, so copies outlive drag caches.
                    var days=name.StartsWith("New7z-drag-",StringComparison.Ordinal)||name.StartsWith("New7z-run-",StringComparison.Ordinal)?2:name.StartsWith("New7z-copy-",StringComparison.Ordinal)?7:0;
                    if(days==0||!Guid.TryParse(name[(name.LastIndexOf('-')+1)..],out _))continue;
                    try{if(!File.GetAttributes(path).HasFlag(System.IO.FileAttributes.ReparsePoint)&&Directory.GetLastWriteTimeUtc(path)<DateTime.UtcNow.AddDays(-days))Directory.Delete(path,true);}catch{}
                }
            }
            catch{}
        }
    }
    private static string ReadEngineVersionLabel()
    {
        try
        {
            var version=FileVersionInfo.GetVersionInfo(System.IO.Path.Combine(AppContext.BaseDirectory,"7z.dll")).ProductVersion;
            if(!string.IsNullOrWhiteSpace(version))return "7-Zip "+version;
        }
        catch(IOException){}
        catch(UnauthorizedAccessException){}
        return "7-Zip";
    }
    private void ApplyLanguage()
    {
        Loc.Language=Loc.Resolve(settings.Language);
        foreach(var item in Navigation.MenuItems.OfType<NavigationViewItem>())
            item.Content=item.Tag?.ToString() switch
            {
                "home"=>T("主页","Home"),
                "archive"=>T("压缩包","Archive"),
                "tasks"=>T("任务中心","Tasks"),
                _=>item.Content
            };
        var settingsLabel=T("设置","Settings");
        SettingsNavigationItem.Content=settingsLabel;
        AutomationProperties.SetName(SettingsNavigationItem,settingsLabel);
        ToolTipService.SetToolTip(SettingsNavigationItem,settingsLabel);
        LocalizePaneToggle();
        var closeLabel=T("关闭提示","Dismiss notification");
        AutomationProperties.SetName(DismissNotification,closeLabel);
        ToolTipService.SetToolTip(DismissNotification,closeLabel);
    }
    private void LocalizePaneToggle()
    {
        if(FindPaneToggle(Navigation) is not { } button)return;
        var label=Navigation.IsPaneOpen?T("关闭导航","Close navigation"):T("打开导航","Open navigation");
        AutomationProperties.SetName(button,label);
        ToolTipService.SetToolTip(button,label);
    }
    private static Button? FindPaneToggle(DependencyObject node)
    {
        if(node is Button {Name:"TogglePaneButton"} button)return button;
        for(var i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
            if(FindPaneToggle(VisualTreeHelper.GetChild(node,i)) is { } child)return child;
        return null;
    }
    private void SaveExplorerLanguage()=>ExplorerPreferencesStore.SetLanguage(Loc.Language,!AppEnvironment.IsStoreBuild);
    private string FormatIconPath(string name)
    {
        name=ExplorerIcons.ArtworkName(name.TrimStart('.').ToLowerInvariant());
        if(settings.FormatIcons!=null&&settings.FormatIcons.TryGetValue(name,out var custom)&&File.Exists(custom))return custom;
        return ThemeIconPath(name);
    }
    private string ThemeIconPath(string name)
    {
        name=name.TrimStart('.').ToLowerInvariant();
        if(settings.FormatIconTheme=="animals")
        {
            var themed=System.IO.Path.Combine(AppContext.BaseDirectory,"Assets","Formats","Animals",name+".png");
            if(File.Exists(themed))return themed;
        }
        return System.IO.Path.Combine(AppContext.BaseDirectory,"Assets","Formats",name+".png");
    }
    private Image? FormatIcon(string path)
    {
        var name=ArchiveFormats.IconFormatForPath(path);
        var file=FormatIconPath(name);
        return File.Exists(file)?new Image{Width=32,Height=32,Source=new BitmapImage(new Uri(file))}:null;
    }
    private static TextBlock Text(string text,int size=14,bool bold=false)=>new(){Text=text,FontSize=size,FontWeight=bold?Microsoft.UI.Text.FontWeights.SemiBold:Microsoft.UI.Text.FontWeights.Normal,TextWrapping=TextWrapping.Wrap};
    private static StackPanel Stack(int space=16)=>new(){Spacing=space};
    private static Button Button(string label,RoutedEventHandler action,bool primary=false)
    {
        var b=new Button{Content=label,Padding=new Thickness(14,7,14,7)};if(primary)b.Style=(Style)Application.Current.Resources["AccentButtonStyle"];b.Click+=action;return b;
    }
    private static Border Card(UIElement child)=>new(){Child=child,Padding=new Thickness(22),CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(1),Style=(Style)Application.Current.Resources["New7zCardStyle"]};
    private static TextBox Input(string label,string value="")=>new(){Header=label,Text=value,HorizontalAlignment=HorizontalAlignment.Stretch};
    private void ShowContent(UIElement content)
    {
        searchTimer?.Stop();
        taskRefreshTimer?.Stop();taskRefreshTimer=null;sharedTaskHost=null;tasksEmptyCard=null;clearTaskHistoryButton=null;batchSummaryText=null;sharedHasEnded=false;
        sharedTaskViews.Clear();
        foreach(var (job,handler) in taskSubscriptions)job.Updated-=handler;
        taskSubscriptions.Clear();ContentHost.Children.Clear();ContentHost.Children.Add(content);
    }
    private void Notify(string text,InfoBarSeverity severity=InfoBarSeverity.Informational,string? actionLabel=null,Action? action=null)
    {
        var message=severity switch
        {
            InfoBarSeverity.Error=>T("错误 · ","Error · ")+text,
            InfoBarSeverity.Warning=>T("警告 · ","Warning · ")+text,
            _=>text
        };
        NotificationText.Text=message;
        var detail=Text(message,11);detail.MaxWidth=480;
        ToolTipService.SetToolTip(NotificationText,detail);
        NotificationAction.Content=null;
        if(actionLabel!=null&&action!=null)
        {
            var button=new HyperlinkButton{Content=actionLabel,FontSize=11,MinHeight=0,Padding=new Thickness(2,0,2,0)};
            button.Click+=(_,_)=>action();
            NotificationAction.Content=button;
        }
        StatusText.Visibility=Visibility.Collapsed;
        Notification.Visibility=Visibility.Visible;
        FrameworkElementAutomationPeer.CreatePeerForElement(NotificationText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
    private void DismissNotification_Click(object sender,RoutedEventArgs args)=>ClearNotification();
    private void ClearNotification()
    {
        Notification.Visibility=Visibility.Collapsed;
        NotificationAction.Content=null;
        StatusText.Visibility=Visibility.Visible;
    }
    private void OpenDefaultAppsSettings()
    {
        try{Process.Start(new ProcessStartInfo(AppEnvironment.IsPackaged?"ms-settings:defaultapps":"ms-settings:defaultapps?registeredAppUser="+Uri.EscapeDataString("New7z")){UseShellExecute=true});}
        catch(Exception ex){Notify(T("无法打开 Windows 设置：","Cannot open Windows Settings: ")+ex.Message,InfoBarSeverity.Error);}
    }
    private void SelectPage(string name)
    {
        var item=name=="settings"?SettingsNavigationItem:Navigation.MenuItems.Cast<NavigationViewItem>().First(i=>i.Tag?.ToString()==name);
        if(!ReferenceEquals(Navigation.SelectedItem,item))Navigation.SelectedItem=item;
        NavigateTo(name);
    }
    private void PaneChanged(NavigationView sender,object args)
    {
        DispatcherQueue.TryEnqueue(LocalizePaneToggle);
        if(!IsAutomationLaunch()&&settings.PaneExpanded!=Navigation.IsPaneOpen)
        {settings.PaneExpanded=Navigation.IsPaneOpen;settings.Save();}
    }
    private void NavigationChanged(NavigationView sender,NavigationViewSelectionChangedEventArgs args)
    {
        if(!initialized)return;
        var selectedItem=args.SelectedItem;
        var next=(selectedItem as NavigationViewItem)?.Tag?.ToString()??"home";
        // Let WinUI finish the sidebar selection before removing the current page's controls.
        DispatcherQueue.TryEnqueue(()=>
        {
            if(next!=page&&ReferenceEquals(sender.SelectedItem,selectedItem))NavigateTo(next);
        });
    }
    private void NavigateTo(string next)
    {
        if(next!=page)settingsCategory=null;
        page=next;RenderPage();
    }
    private void RenderPage(){if(page=="archive")ShowArchive();else if(page=="tasks")ShowTasks();else if(page=="settings")ShowSettings();else ShowHome();}
    private void ShowHome()
    {
        var version=++homeVersion;
        var content=Stack(24);content.Children.Add(Text(T("主页","Home"),28,true));content.Children.Add(Text(T("打开压缩包，或将文件打包分享。","Open an archive, or pack files to share.")));
        var actions=new StackPanel{Orientation=Orientation.Horizontal,Spacing=10};actions.Children.Add(Button(T("打开压缩包","Open archive"),async(_,_)=>{var f=await PickArchiveAsync();if(f!=null)await OpenArchiveAsync(f);}));actions.Children.Add(Button(T("新建压缩","New archive"),async(_,_)=>await CreateDialogAsync(),true));actions.Children.Add(Button(T("批量压缩","Batch compress"),async(_,_)=>await BatchCompressDialogAsync()));actions.Children.Add(Button(T("批量解压","Batch extract"),async(_,_)=>await BatchExtractDialogAsync()));content.Children.Add(actions);
        var drop=Stack(10);drop.Children.Add(Text(T("把文件或文件夹拖到窗口","Drop files or folders here"),22,true));var pick=new StackPanel{Orientation=Orientation.Horizontal,Spacing=10};pick.Children.Add(Button(T("选择文件","Choose files"),async(_,_)=>{var paths=await PickFilesAsync();if(paths.Count>0)await CreateDialogAsync(paths);}));pick.Children.Add(Button(T("选择文件夹","Choose folder"),async(_,_)=>{var path=await PickFolderAsync();if(path!=null)await CreateDialogAsync([path]);}));drop.Children.Add(pick);content.Children.Add(Card(drop));
        if(settings.ShowRecent)
        {
        var recent=Stack(8);recent.Children.Add(Text(T("最近使用","Recent"),18,true));
        var unavailable=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var cleanup=Button(T("清理失效记录","Remove unavailable"),(_,_)=>{settings.Recent.RemoveAll(unavailable.Contains);settings.Save();ShowHome();});cleanup.Visibility=Visibility.Collapsed;
        var availability=new List<(string Path,TextBlock Location,Button Open,Image Icon)>();
        foreach(var path in settings.Recent.Take(12).ToList())
        {
            var row=new Grid{ColumnSpacing=12};row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            var icon=new Image{Width=32,Height=32,VerticalAlignment=VerticalAlignment.Center};row.Children.Add(icon);
            var labels=Stack(3);labels.Children.Add(Text(System.IO.Path.GetFileName(path),14,true));
            var location=Text(path,12);location.Opacity=0.65;labels.Children.Add(location);Grid.SetColumn(labels,1);row.Children.Add(labels);
            var open=Button(T("打开","Open"),async(_,_)=>await OpenArchiveAsync(path));open.VerticalAlignment=VerticalAlignment.Center;Grid.SetColumn(open,2);row.Children.Add(open);
            availability.Add((path,location,open,icon));
            var remove=Button(T("移除","Remove"),(_,_)=>{settings.Recent.Remove(path);settings.Save();ShowHome();});remove.VerticalAlignment=VerticalAlignment.Center;ToolTipService.SetToolTip(remove,T("从最近使用中移除这一条","Remove this item from Recent"));Grid.SetColumn(remove,3);row.Children.Add(remove);
            recent.Children.Add(Card(row));
        }
        if(settings.Recent.Count==0)recent.Children.Add(Text(T("还没有最近记录。打开一份压缩包开始。","No recent items yet. Open an archive to start.")));
        else
        {
            var actionsRow=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};
            actionsRow.Children.Add(cleanup);
            actionsRow.Children.Add(Button(T("清空最近记录","Clear recent"),async(_,_)=>{var d=Dialog(T("清空最近记录？","Clear recent items?"),Text(T("仅移除应用内记录，不删除文件。","This only clears the in-app list; files are not deleted.")),T("清空记录","Clear"));if(await ShowDialogAsync(d)==ContentDialogResult.Primary){settings.Recent.Clear();settings.Save();ShowHome();}}));
            recent.Children.Add(actionsRow);
        }
        content.Children.Add(recent);
        foreach(var item in availability)_=CheckRecentAsync(item,version,exists=>{if(!exists)unavailable.Add(item.Path);cleanup.Content=T($"清理失效记录（{unavailable.Count}）",$"Remove unavailable ({unavailable.Count})");cleanup.Visibility=unavailable.Count>0?Visibility.Visible:Visibility.Collapsed;});
        }
        ShowContent(new ScrollViewer{Content=content,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
    }
    private async Task CheckRecentAsync((string Path,TextBlock Location,Button Open,Image Icon) item,long version,Action<bool> available)
    {
        try
        {
            // Unavailable shares/removable media must not block the first frame.
            var iconPath=FormatIconPath(ArchiveFormats.IconFormatForPath(item.Path));
            var result=await Task.Run(()=> (Exists:File.Exists(item.Path),Icon:File.Exists(iconPath)?iconPath:null));
            if(version!=homeVersion||page!="home")return;
            item.Open.IsEnabled=result.Exists;
            available(result.Exists);
            item.Location.Text=result.Exists?item.Path:item.Path+T("（文件不存在）"," (file not found)");
            if(result.Icon!=null)item.Icon.Source=new BitmapImage(new Uri(result.Icon));
        }
        catch{} // Recent-item metadata is optional; opening still reports the real error.
    }
    private async Task<string?> PickArchiveAsync()
    {
        var picker=new FileOpenPicker();InitializeWithWindow.Initialize(picker,Hwnd);picker.FileTypeFilter.Add("*");return (await picker.PickSingleFileAsync())?.Path;
    }
    private async Task<List<string>> PickFilesAsync()
    {
        var picker=new FileOpenPicker();InitializeWithWindow.Initialize(picker,Hwnd);picker.FileTypeFilter.Add("*");return (await picker.PickMultipleFilesAsync()).Select(f=>f.Path).ToList();
    }
    private async Task<string?> PickFolderAsync(){var picker=new FolderPicker();InitializeWithWindow.Initialize(picker,Hwnd);picker.FileTypeFilter.Add("*");return (await picker.PickSingleFolderAsync())?.Path;}
    private async void FilesDropped(object sender,DragEventArgs e)
    {
        if(e.Handled)return;
        if(dragData!=null){e.Handled=true;return;}
        if(!e.DataView.Contains(StandardDataFormats.StorageItems))return;e.Handled=true;var deferral=e.GetDeferral();
        try{var items=await e.DataView.GetStorageItemsAsync();var paths=items.Select(i=>i.Path).ToList();if(paths.Count==0)return;if(page=="archive"&&archive!=null){await AddSourcesAsync(paths);return;}if(paths.Count>1&&paths.All(IsArchivePath)){await BatchExtractDialogAsync(paths);return;}if(paths.Count==1&&IsArchivePath(paths[0]))await OpenArchiveAsync(paths[0]);else if(paths.Count>0)await CreateDialogAsync(paths);}catch(Exception ex){Notify(ex.Message,InfoBarSeverity.Error);}finally{deferral.Complete();}
    }
    private string? FindSavedPassword(string path)
    {
        try{return PasswordStore.Find(path);}
        catch(Exception ex){Notify(T("无法读取密码库：","Could not read the password manager: ")+ex.Message,InfoBarSeverity.Error);return null;}
    }
    private void RememberPassword(string path,string? value)
    {
        try{PasswordStore.Remember(path,value);}
        catch(Exception ex){Notify(T("无法保存密码：","Could not save the password: ")+ex.Message,InfoBarSeverity.Error);}
    }
    private void ForgetPassword(string path)
    {
        try{PasswordStore.Forget(path);}
        catch(Exception ex){Notify(T("无法更新密码库：","Could not update the password manager: ")+ex.Message,InfoBarSeverity.Error);}
    }
    private async Task<string?> AskPasswordAsync(string? archivePath=null,bool incorrectPassword=false,bool extraction=false)
    {
        var box=new PasswordBox{Header=T("压缩包密码","Archive password"),PasswordRevealMode=PasswordRevealMode.Peek};
        if(!string.IsNullOrWhiteSpace(archivePath))box.Password=FindSavedPassword(archivePath)??"";
        var content=new StackPanel{Spacing=10};if(!string.IsNullOrWhiteSpace(archivePath))content.Children.Add(Text(System.IO.Path.GetFileName(archivePath),13,true));
        if(incorrectPassword)content.Children.Add(Text(extraction
            ?T("密码错误，请重新输入。尚未创建解压文件夹。","Incorrect password. Try again. No extraction folder has been created.")
            :T("密码错误，请重新输入。","Incorrect password. Try again."),13));
        content.Children.Add(box);
        if(SavedPasswordPicker.Create(box) is {} savedPasswords)content.Children.Add(savedPasswords);
        content.Children.Add(Text(T("密码验证成功后会加密保存在此 Windows 用户下，可在设置 → 密码管理中查看或删除。","After validation, the password is encrypted for this Windows user. Manage it in Settings → Password manager."),12));
        var d=Dialog(T("输入密码","Enter password"),content,T("继续","Continue"));var result=await ShowDialogAsync(d);var value=result==ContentDialogResult.Primary?box.Password:null;box.Password="";return value;
    }
    private async Task OpenArchiveAsync(string path,bool remember=true)
    {
        path=ArchiveFormats.NormalizeVolumePath(path);
        archiveMetadataCancellation?.Cancel();archiveMetadataCancellation=null;++archiveMetadataReadVersion;loadedArchiveMetadataMask=0;
        openCancellation?.Cancel();var version=++openVersion;var tokenSource=new CancellationTokenSource();openCancellation=tokenSource;var token=tokenSource.Token;
        StatusText.Text=T("正在读取压缩包…","Reading archive…");ClearNotification();string? key=FindSavedPassword(path);
        try
        {
            var metadataMask=ArchiveMetadataMask();IReadOnlyList<ArchiveEntry> list;
            while(true){try{list=await engine.ListAsync(path,key,token,metadataMask);break;}catch(ArchivePasswordException){if(version!=openVersion)return;var incorrect=key!=null;if(key!=null){ForgetPassword(path);key=null;}key=await AskPasswordAsync(path,incorrect);if(key==null)return;}}
            if(version!=openVersion)return;
            RememberPassword(path,key);
            archive=System.IO.Path.GetFullPath(path);password=key;entries=list;loadedArchiveMetadataMask=metadataMask;folder="";query="";
            if(remember&&settings.ShowRecent){settings.Recent.RemoveAll(p=>string.Equals(p,archive,StringComparison.OrdinalIgnoreCase));settings.Recent.Insert(0,archive);settings.Recent=settings.Recent.Take(20).ToList();settings.Save();}
            SelectPage("archive");Title=System.IO.Path.GetFileName(archive)+" · New7z";
        }
        catch(OperationCanceledException){}catch(Exception ex){if(version==openVersion)Notify(ex.Message,InfoBarSeverity.Error);}
        finally{if(version==openVersion)StatusText.Text="";tokenSource.Dispose();if(ReferenceEquals(openCancellation,tokenSource))openCancellation=null;}
    }
    private IReadOnlyList<ArchiveEntry> CurrentRows()
    {
        if(ReferenceEquals(cachedEntries,entries)&&cachedFolder==folder)return ArchiveSorting.Sort(cachedFolderRows.Where(e=>e.Name.Contains(query,StringComparison.CurrentCultureIgnoreCase)),sortColumn,sortDescending);
        var prefix=folder.Length==0?"":folder+"/";var rows=new Dictionary<string,ArchiveEntry>(StringComparer.Ordinal);
        foreach(var entry in entries){var path=entry.NormalizedPath;if(!path.StartsWith(prefix,StringComparison.Ordinal)||path==folder)continue;var relative=path[prefix.Length..];var slash=relative.IndexOf('/');if(slash>=0){var name=relative[..slash];var full=prefix+name;if(!rows.ContainsKey(full))rows[full]=new(){Index=uint.MaxValue,Path=full,IsDirectory=true};}else rows[path]=entry;}
        cachedEntries=entries;cachedFolder=folder;cachedFolderRows=rows.Values.ToArray();
        return ArchiveSorting.Sort(cachedFolderRows.Where(e=>e.Name.Contains(query,StringComparison.CurrentCultureIgnoreCase)),sortColumn,sortDescending);
    }
    private void RefreshRows()
    {
        if(fileList==null)return;
        var selected=preservedArchiveSelection??fileList.SelectedItems.OfType<ArchiveRow>().Select(r=>(r.Entry.Index,r.FullPath)).ToHashSet();preservedArchiveSelection=null;
        var rows=CurrentRows().Select(entry=>new ArchiveRow(entry,settings.UseSystemArchiveEntryIcons)).ToArray();
        foreach(var row in rows)row.PropertyChanged+=ArchiveRowPropertyChanged;
        visibleRowCount=rows.Length;updatingRows=true;
        try
        {
            fileList.ItemsSource=rows;
            foreach(var row in rows)if(selected.Contains((row.Entry.Index,row.FullPath)))fileList.SelectedItems.Add(row);
            SyncGridSelectionProperties();
        }
        finally{updatingRows=false;}
        UpdateSelectionDetails();
    }
    private void ShowArchive()
    {
        if(archive==null){var empty=Stack();empty.Children.Add(Text(T("打开一份压缩包","Open an archive"),28,true));empty.Children.Add(Text(T("支持 7z、ZIP、RAR 等格式读取。","Reads 7z, ZIP, RAR and more.")));empty.Children.Add(Button(T("打开压缩包","Open archive"),async(_,_)=>{var f=await PickArchiveAsync();if(f!=null)await OpenArchiveAsync(f);},true));ShowContent(empty);return;}
        var grid=new Grid{RowSpacing=16};grid.RowDefinitions.Add(new(){Height=GridLength.Auto});grid.RowDefinitions.Add(new(){Height=GridLength.Auto});grid.RowDefinitions.Add(new(){Height=GridLength.Auto});grid.RowDefinitions.Add(new(){Height=GridLength.Auto});grid.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});grid.RowDefinitions.Add(new(){Height=GridLength.Auto});
        var heading=Stack(6);
        var archiveTitle=new Grid{ColumnSpacing=10};
        archiveTitle.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        archiveTitle.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        if(FormatIcon(archive) is Image archiveIcon)archiveTitle.Children.Add(archiveIcon);
        var archiveName=Text(System.IO.Path.GetFileName(archive),26,true);Grid.SetColumn(archiveName,1);archiveTitle.Children.Add(archiveName);
        heading.Children.Add(archiveTitle);
        var location=Text(archive,12);location.Opacity=0.65;heading.Children.Add(location);grid.Children.Add(heading);
        var actions=new Grid{ColumnSpacing=12,RowSpacing=8};
        actions.ColumnDefinitions.Add(new(){Width=GridLength.Auto});actions.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});actions.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        actions.RowDefinitions.Add(new(){Height=GridLength.Auto});actions.RowDefinitions.Add(new(){Height=GridLength.Auto});
        var primaryActions=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};
        primaryActions.Children.Add(Button(T("全部解压","Extract all"),async(_,_)=>await ExtractDialogAsync(entries,wholeArchive:true),true));primaryActions.Children.Add(Button(T("解压选中","Extract selected"),async(_,_)=>{var chosen=SelectedEntries();if(chosen.Count>0)await ExtractDialogAsync(chosen);else Notify(T("请先选择文件或文件夹。","Select files or folders first."));}));
        var copySelected=Button(T("复制选中","Copy selected"),async(_,_)=>await CopySelectedAsync());ToolTipService.SetToolTip(copySelected,T("复制到剪贴板，可在资源管理器中粘贴（Ctrl+C）","Copy to the clipboard so you can paste in Explorer (Ctrl+C)"));primaryActions.Children.Add(copySelected);
        var canModify=ArchiveEngine.SupportsUpdate(archive);
        var addFiles=Button(T("添加文件","Add files"),async(_,_)=>await AddToArchiveAsync());addFiles.IsEnabled=canModify;if(!canModify)ToolTipService.SetToolTip(addFiles,T("当前格式只能读取；仅 7z 和 ZIP 支持修改。","This format is read-only; only 7z and ZIP can be modified."));primaryActions.Children.Add(addFiles);
        var deleteEntries=Button(T("删除","Delete"),async(_,_)=>await DeleteSelectedAsync());deleteEntries.IsEnabled=canModify;if(!canModify)ToolTipService.SetToolTip(deleteEntries,T("当前格式只能读取；仅 7z 和 ZIP 支持修改。","This format is read-only; only 7z and ZIP can be modified."));primaryActions.Children.Add(deleteEntries);
        actions.Children.Add(primaryActions);
        var secondaryActions=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8,HorizontalAlignment=HorizontalAlignment.Right};
        secondaryActions.Children.Add(Button(T("预览","Preview"),async(_,_)=>{if(fileList?.SelectedItems.Count==1)await ActivateRowAsync(((ArchiveRow)fileList.SelectedItem).Entry);else Notify(T("请选择一个文件以预览。","Select one file to preview."));}));secondaryActions.Children.Add(Button(T("测试完整性","Test archive"),(_,_)=>{var current=archive;var pw=password;QueueJob(T("测试 ","Test ")+System.IO.Path.GetFileName(current),current,(p,ct)=>engine.TestAsync(current,pw,p,ct));}));secondaryActions.Children.Add(Button(T("新建压缩","New archive"),async(_,_)=>await CreateDialogAsync()));
        Grid.SetColumn(secondaryActions,2);actions.Children.Add(secondaryActions);Grid.SetRow(actions,1);grid.Children.Add(actions);
        // Keep every command reachable at the 900 DIP minimum width: when both groups no
        // longer fit on one line, the secondary commands drop below the primary ones.
        var secondaryStacked=false;
        void ArrangeActions()
        {
            // Measure against the page, not the grid: an overfull Auto column reports its
            // desired width, which would look like enough room for a second line.
            var narrow=grid.ActualWidth>0&&grid.ActualWidth<primaryActions.ActualWidth+secondaryActions.ActualWidth+actions.ColumnSpacing;
            if(narrow==secondaryStacked)return;
            secondaryStacked=narrow;
            Grid.SetRow(secondaryActions,narrow?1:0);
            Grid.SetColumn(secondaryActions,narrow?0:2);
            Grid.SetColumnSpan(secondaryActions,narrow?3:1);
            secondaryActions.HorizontalAlignment=narrow?HorizontalAlignment.Left:HorizontalAlignment.Right;
        }
        actions.SizeChanged+=(_,_)=>ArrangeActions();grid.SizeChanged+=(_,_)=>ArrangeActions();
        var pathbar=new Grid{ColumnSpacing=10};pathbar.ColumnDefinitions.Add(new(){Width=GridLength.Auto});pathbar.ColumnDefinitions.Add(new(){Width=GridLength.Auto});pathbar.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});pathbar.ColumnDefinitions.Add(new(){Width=new GridLength(260)});
        pathbar.Children.Add(Button(T("↑ 上一级","↑ Up"),(_,_)=>SetFolder(folder.Contains('/')?folder[..folder.LastIndexOf('/')]:"")));
        var viewToggles=new StackPanel{Orientation=Orientation.Horizontal,Spacing=2,VerticalAlignment=VerticalAlignment.Center};
        listViewToggle=new ToggleButton{Content=new FontIcon{Glyph="\uE8FD",FontSize=16},Padding=new Thickness(0),Width=36,Height=34,CornerRadius=new CornerRadius(4)};
        gridViewToggle=new ToggleButton{Content=new FontIcon{Glyph="\uF0E2",FontSize=16},Padding=new Thickness(0),Width=36,Height=34,CornerRadius=new CornerRadius(4)};
        AutomationProperties.SetName(listViewToggle,T("列表视图","List view"));AutomationProperties.SetName(gridViewToggle,T("网格视图","Grid view"));
        ToolTipService.SetToolTip(listViewToggle,T("列表视图","List view"));ToolTipService.SetToolTip(gridViewToggle,T("网格视图","Grid view"));
        listViewToggle.Click+=(_,_)=>SetArchiveViewMode("list");gridViewToggle.Click+=(_,_)=>SetArchiveViewMode("grid");viewToggles.Children.Add(listViewToggle);viewToggles.Children.Add(gridViewToggle);Grid.SetColumn(viewToggles,1);pathbar.Children.Add(viewToggles);
        folderLabel=Text(T("根目录","Root")+(folder.Length>0?" / "+folder:""));folderLabel.VerticalAlignment=VerticalAlignment.Center;Grid.SetColumn(folderLabel,2);pathbar.Children.Add(folderLabel);
        searchBox=new TextBox{PlaceholderText=T("搜索当前目录","Search this folder"),Text=query};Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(searchBox,T("搜索当前目录","Search this folder"));searchBox.TextCompositionStarted+=(_,_)=>{searchComposing=true;searchTimer?.Stop();};searchBox.TextCompositionEnded+=(_,_)=>{searchComposing=false;ScheduleSearch();};searchBox.TextChanged+=(_,_)=>ScheduleSearch();Grid.SetColumn(searchBox,3);pathbar.Children.Add(searchBox);Grid.SetRow(pathbar,2);grid.Children.Add(pathbar);
        var viewOptions=new Grid{ColumnSpacing=12};viewOptions.ColumnDefinitions.Add(new(){Width=GridLength.Auto});viewOptions.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});viewOptions.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        gridSelectAllCheck=new CheckBox{Content=T("全选","Select all"),VerticalAlignment=VerticalAlignment.Center,Visibility=Visibility.Collapsed};AutomationProperties.SetName(gridSelectAllCheck,T("全选当前目录","Select all items in this folder"));gridSelectAllCheck.Checked+=(_,_)=>SetAllRowsSelected(true);gridSelectAllCheck.Unchecked+=(_,_)=>SetAllRowsSelected(false);viewOptions.Children.Add(gridSelectAllCheck);
        var sizeOptions=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8,VerticalAlignment=VerticalAlignment.Center};
        gridSizeSlider=new Slider{Minimum=144,Maximum=320,StepFrequency=16,SmallChange=16,LargeChange=32,Width=180,Value=settings.ArchiveGridItemSize,VerticalAlignment=VerticalAlignment.Center};
        AutomationProperties.SetName(gridSizeSlider,T("网格卡片大小","Grid tile size"));ToolTipService.SetToolTip(gridSizeSlider,T("拖动调整网格卡片大小","Drag to resize grid tiles"));
        gridSizeSlider.ValueChanged+=(_,e)=>{var value=UserSettings.NormalizeArchiveGridItemSize((int)Math.Round(e.NewValue));settings.ArchiveGridItemSize=value;if(settings.ArchiveViewMode=="grid"){ApplyGridItemSize();ScheduleGridThumbnailRefresh();DispatcherQueue.TryEnqueue(()=>{fileList?.UpdateLayout();ApplyGridItemSize();});}settings.Save();};
        sizeOptions.Children.Add(gridSizeSlider);Grid.SetColumn(sizeOptions,2);viewOptions.Children.Add(sizeOptions);Grid.SetRow(viewOptions,3);grid.Children.Add(viewOptions);
        var table=new Grid{MinWidth=640};table.RowDefinitions.Add(new(){Height=GridLength.Auto});table.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        // Column-for-column copy of the row template, with a leading spacer for the
        // selection checkbox column that the ListView item container renders.
        var header=new Grid{ColumnSpacing=0,Margin=new Thickness(16,10,16,10)};
        archiveListHeader=header;
        header.ColumnDefinitions.Add(new(){Width=new GridLength(21)});
        header.ColumnDefinitions.Add(new(){Width=new GridLength(26)});
        var columns=VisibleArchiveColumns();
        for(var i=0;i<columns.Length;i++)
        {
            var column=columns[i];
            var width=column.Bit==0?new GridLength(1,GridUnitType.Star):new GridLength(!settings.ShowsColumn(column.Bit)?0:column.Bit switch{UserSettings.ColumnSize=>sizeColumnWidth,UserSettings.ColumnPacked=>packedColumnWidth,UserSettings.ColumnModified=>modifiedColumnWidth,_=>column.Width});
            var definition=new ColumnDefinition{Width=width};header.ColumnDefinitions.Add(definition);
            if(column.Bit==0)nameColumn=definition;else if(column.Bit==UserSettings.ColumnSize)sizeColumn=definition;else if(column.Bit==UserSettings.ColumnPacked)packedColumn=definition;else if(column.Bit==UserSettings.ColumnModified)modifiedColumn=definition;
        }
        selectAllCheck=new CheckBox{MinWidth=0,Padding=new Thickness(0),Margin=new Thickness(-1.7,0,0,0),HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center,IsThreeState=false};
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(selectAllCheck,T("全选","Select all"));
        ToolTipService.SetToolTip(selectAllCheck,T("选中当前目录的所有条目（Ctrl+A）","Select every item in this folder (Ctrl+A)"));
        selectAllCheck.Checked+=(_,_)=>SetAllRowsSelected(true);selectAllCheck.Unchecked+=(_,_)=>SetAllRowsSelected(false);
        header.Children.Add(selectAllCheck);
        sortHeaders.Clear();
        void AddHeader(string text,int column,ArchiveSortColumn key)
        {
            var label=new Button{Content=text,FontSize=12,Padding=new Thickness(column>=3?8:0,4,0,4),HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Left,Background=new SolidColorBrush(Colors.Transparent),BorderThickness=new Thickness(0)};
            label.Click+=(_,_)=>{if(sortColumn==key)sortDescending=!sortDescending;else{sortColumn=key;sortDescending=false;}UpdateSortHeaders();RefreshRows();};sortHeaders[key]=label;
            Grid.SetColumn(label,column);header.Children.Add(label);
        }
        for(var i=0;i<columns.Length;i++)
        {
            var column=columns[i];
            if(column.Sort is {} key)AddHeader(column.Label,i+2,key);
            else
            {
                var label=new TextBlock{Text=column.Label,FontSize=12,Margin=new Thickness(i==0?0:8,4,0,4),VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
                Grid.SetColumn(label,i+2);header.Children.Add(label);
            }
        }
        UpdateSortHeaders();
        AddColumnResize(header,2,nameColumn??throw new InvalidOperationException("The name column was not created."),width=>nameColumnWidth=width,120,800);
        var sizeIndex=Array.FindIndex(columns,column=>column.Bit==UserSettings.ColumnSize)+2;var packedIndex=Array.FindIndex(columns,column=>column.Bit==UserSettings.ColumnPacked)+2;var modifiedIndex=Array.FindIndex(columns,column=>column.Bit==UserSettings.ColumnModified)+2;
        if(settings.ShowsColumn(UserSettings.ColumnSize)&&sizeColumn is {} sizeDefinition)AddColumnResize(header,sizeIndex,sizeDefinition,width=>sizeColumnWidth=width,60,600);
        if(settings.ShowsColumn(UserSettings.ColumnPacked)&&packedColumn is {} packedDefinition)AddColumnResize(header,packedIndex,packedDefinition,width=>packedColumnWidth=width,60,600);
        if(settings.ShowsColumn(UserSettings.ColumnModified)&&modifiedColumn is {} modifiedDefinition)AddColumnResize(header,modifiedIndex,modifiedDefinition,width=>modifiedColumnWidth=width,80,600);
        header.AddHandler(UIElement.PointerPressedEvent,new PointerEventHandler((_,e)=>{if(!e.GetCurrentPoint(header).Properties.IsRightButtonPressed)return;e.Handled=true;ShowColumnMenu(header);}),true);
        ToolTipService.SetToolTip(header,T("右键选择要显示的列","Right-click to choose columns"));
        table.Children.Add(header);
        fileList=new ListView{SelectionMode=ListViewSelectionMode.Multiple,IsMultiSelectCheckBoxEnabled=true,HorizontalContentAlignment=HorizontalAlignment.Stretch,CanDragItems=true};
        fileList.ItemContainerTransitions=[];
        fileList.ContainerContentChanging+=(sender,e)=>
        {
            if(e.Item is not ArchiveRow row)return;
            if(e.InRecycleQueue){row.Thumbnail=null;return;}
            if(row.UseSystemIcons)_=LoadSystemIconAsync(row);
            if(settings.ArchiveViewMode=="grid"&&row.Entry.IsImage)_=LoadGridThumbnailAsync(row);
        };
        fileList.DoubleTapped+=(_,e)=>{
            var point=e.GetPosition(fileList);
            var elements=VisualTreeHelper.FindElementsInHostCoordinates(point,fileList).ToList();
            if(elements.Any(x=>x is CheckBox))return;
            if(RowAt(point) is { } row)
            {
                e.Handled=true;var entry=row.Entry;var sourceArchive=archive;var sourceFolder=folder;
                // Finish the routed gesture and ListView selection before the
                // preview takes focus. There is only one activation per open.
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,async()=>
                {
                    if(page=="archive"&&archive==sourceArchive&&folder==sourceFolder)
                        await ActivateRowAsync(entry,settings.GetArchiveEntryDoubleClickMode());
                });
            }
        };fileList.KeyDown+=async(_,e)=>{if(e.Key==VirtualKey.Enter&&fileList.SelectedItem is ArchiveRow row){e.Handled=true;await ActivateRowAsync(row.Entry,settings.GetArchiveEntryDoubleClickMode());}else if(e.Key==VirtualKey.Delete){e.Handled=true;await DeleteSelectedAsync();}else if(e.Key==VirtualKey.C&&IsControlDown()){e.Handled=true;await CopySelectedAsync();}else if(e.Key==VirtualKey.A&&IsControlDown()){e.Handled=true;SelectAllRows();}};
        // WinUI owns gesture recognition and input tracking. A native data object
        // supplies 7-Zip-style delayed rendering through IDataObjectProvider.
        fileList.DragItemsStarting+=FileListDragItemsStarting;
        fileList.DragItemsCompleted+=FileListDragItemsCompleted;
        fileList.DragStarting+=(_,e)=>{e.AllowedOperations=DataPackageOperation.Copy|DataPackageOperation.Move;};
        fileList.AllowDrop=true;
        fileList.AddHandler(UIElement.DragOverEvent,new DragEventHandler((_,e)=>UpdateDragOver(e)),true);
        fileList.AddHandler(UIElement.DropEvent,new DragEventHandler(FilesDropped),true);
        // Opened by hand, not as ContextFlyout. The framework would place the popup on the
        // pointer, and that window's shadow then shows the wait or resize cursor.
        var rowMenu=new MenuFlyout();
        rowContextMenu=rowMenu;
        fileList.PointerPressed+=(_,e)=>{
            var pressed=e.GetCurrentPoint(fileList);
            if(!pressed.Properties.IsRightButtonPressed)return;
            if(RowAt(pressed.Position) is not {} row)return;
            if(!fileList.SelectedItems.Contains(row)){fileList.SelectedItems.Clear();fileList.SelectedItems.Add(row);}
            PopulateRowMenu(rowMenu);
        };
        fileList.ContextRequested+=(_,e)=>{
            e.Handled=true;
            if(!e.TryGetPosition(fileList,out var point)){ShowRowMenuFromKeyboard(rowMenu);return;}
            if(RowAt(point) is not {} row)return;
            if(!fileList.SelectedItems.Contains(row)){fileList.SelectedItems.Clear();fileList.SelectedItems.Add(row);}
            PopulateRowMenu(rowMenu);
            if(rowMenu.Items.Count==0)return;
            ShowRowMenuClearOfPointer(rowMenu,point);
        };
        fileList.SelectionChanged+=(_,_)=>{SyncGridSelectionProperties();QueueSelectionDetails();PopulateRowMenu(rowMenu);};Grid.SetRow(fileList,1);table.Children.Add(fileList);fileList.Loaded+=(_,_)=>ApplyGridItemSize();fileList.LayoutUpdated+=(_,_)=>ApplyGridItemSize();
        var workspace=new Grid{ColumnSpacing=16};workspace.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});workspace.ColumnDefinitions.Add(new(){Width=new GridLength(200)});
        archiveTableScroll=new ScrollViewer{Content=table,HorizontalScrollMode=ScrollMode.Enabled,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollMode=ScrollMode.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};workspace.Children.Add(archiveTableScroll);
        archivePropertiesPanel=CreateArchivePropertiesPanel();Grid.SetColumn(archivePropertiesPanel,1);workspace.Children.Add(archivePropertiesPanel);Grid.SetRow(workspace,4);grid.Children.Add(workspace);
        _=LoadArchiveCommentAsync(archivePropertiesPanel);
        countLabel=Text("",12);Grid.SetRow(countLabel,5);grid.Children.Add(countLabel);ApplyArchiveViewMode();RefreshRows();ShowContent(grid);
    }
    private List<ArchiveEntry> SelectedEntries()
    {
        return ExpandSelectedEntries(fileList?.SelectedItems.Cast<ArchiveRow>().Select(r=>r.Entry)??[]);
    }
    private List<ArchiveEntry> ExpandSelectedEntries(IEnumerable<ArchiveEntry> selectedRows)
    {
        var selected=selectedRows.ToList();
        var fileIndices=selected.Where(e=>!e.IsDirectory).Select(e=>e.Index).ToHashSet();
        var folders=selected.Where(e=>e.IsDirectory).Select(e=>e.NormalizedPath).ToArray();
        return entries.Where(e=>fileIndices.Contains(e.Index)||folders.Any(folder=>e.NormalizedPath==folder||e.NormalizedPath.StartsWith(folder+"/",StringComparison.Ordinal))).ToList();
    }
    private static readonly HashSet<string> InstallerExtensions=new(StringComparer.OrdinalIgnoreCase){".exe",".msi",".msix",".appx",".msu"};
    private static bool IsInstallerEntry(ArchiveEntry entry)=>!entry.IsDirectory&&!entry.IsLink&&InstallerExtensions.Contains(entry.Extension);
    private async Task ActivateRowAsync(ArchiveEntry entry,ArchiveEntryOpenMode mode=ArchiveEntryOpenMode.Preview)
    {
        if(entry.IsDirectory)SetFolder(entry.NormalizedPath);
        else if(IsInstallerEntry(entry))await RunEntryAsync(entry);
        else if(mode==ArchiveEntryOpenMode.SystemApp||
            (mode==ArchiveEntryOpenMode.PreviewOrSystemApp&&!entry.IsLink&&!entry.IsImage&&!entry.IsText))
            await OpenExtractedEntryAsync(entry);
        else await ShowPreviewAsync(entry);
    }

    private Task RunEntryAsync(ArchiveEntry entry)=>OpenExtractedEntryAsync(entry,runInstaller:true);

    private async Task OpenExtractedEntryAsync(ArchiveEntry entry,bool runInstaller=false)
    {
        if(archive is not {} currentArchive)return;
        if(entry.IsLink)
        {
            Notify(T("链接条目不能使用系统应用打开。","Link entries cannot be opened with a system app."),InfoBarSeverity.Warning);
            return;
        }
        var version=openVersion;
        if(runInstaller)
        {
            var confirm=Dialog(T("运行压缩包内的程序？","Run this program from the archive?"),
                Text(T($"将先把 {entry.Name} 解压到临时目录，再启动它。只对可信来源的文件运行。",$"This extracts {entry.Name} to a temporary folder and then starts it. Only run files from sources you trust.")),T("运行","Run"));
            confirm.DefaultButton=ContentDialogButton.Close;
            if(await ShowDialogAsync(confirm)!=ContentDialogResult.Primary||version!=openVersion)return;
        }
        var key=await EnsurePasswordAsync();
        if(key is null||version!=openVersion)return;
        var tempDirectory=SharedShellStorage.TempFolder;
        var operation=(runInstaller?T("准备运行 ","Prepare to run "):T("打开 ","Open "))+entry.Name;
        QueueJob(operation,tempDirectory,async(progress,cancellation)=>
        {
            // Each attempt gets a fresh copy. A successful launch keeps it available to the app.
            var tempRoot=System.IO.Path.Combine(tempDirectory,"New7z-run-"+Guid.NewGuid().ToString("N"));
            var target=ArchiveEngine.ResolveOutput(tempRoot,entry.NormalizedPath);
            try
            {
                await engine.ExtractAsync(currentArchive,[entry],tempRoot,ConflictPolicy.Rename,key,progress,cancellation);
                cancellation.ThrowIfCancellationRequested();
                if(!File.Exists(target))throw new IOException(T("解压后的文件不存在。","The extracted file is missing."));
                if(runInstaller)
                {
                    using var process=Process.Start(new ProcessStartInfo(target){UseShellExecute=true,WorkingDirectory=System.IO.Path.GetDirectoryName(target)??tempRoot});
                }
                else
                {
                    var file=await StorageFile.GetFileFromPathAsync(target);
                    cancellation.ThrowIfCancellationRequested();
                    if(!await Launcher.LaunchFileAsync(file))
                        throw new IOException(T("Windows 无法打开此文件。可以先将它解压到指定位置。","Windows could not open this file. You can extract it to a folder first."));
                }
            }
            catch
            {
                await Task.Run(()=>{try{if(Directory.Exists(tempRoot))Directory.Delete(tempRoot,true);}catch{}});
                throw;
            }
        },false);
    }
    private ContentDialog Dialog(string title,UIElement content,string? primary=null)=>new(){Title=title,Content=content,PrimaryButtonText=primary??T("确定","OK"),CloseButtonText=T("取消","Cancel"),DefaultButton=ContentDialogButton.Primary,XamlRoot=Root.XamlRoot,RequestedTheme=Root.RequestedTheme};
    private readonly SemaphoreSlim dialogGate=new(1,1);
    // WinUI allows only one ContentDialog at a time; a second ShowAsync (for example from a
    // fast second click) throws and used to crash the app as an unhandled async exception.
    private async Task<ContentDialogResult> ShowDialogAsync(ContentDialog dialog)
    {
        await dialogGate.WaitAsync();
        try
        {
            if(Root.XamlRoot==null)return ContentDialogResult.None;
            return await dialog.ShowAsync();
        }
        catch(Exception ex){Notify(T("无法显示对话框：","Cannot show the dialog: ")+ex.Message,InfoBarSeverity.Error);return ContentDialogResult.None;}
        finally{dialogGate.Release();}
    }
    private async Task CreateDialogAsync(List<string>? sources=null)
    {
        sources??=[];var panel=Stack(14);var list=Text(sources.Count>0?string.Join(Environment.NewLine,sources):T("请选择来源文件或文件夹","Choose source files or folders"),12);panel.Children.Add(list);
        var sourceActions=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};sourceActions.Children.Add(Button(T("添加文件","Add files"),async(_,_)=>{sources.AddRange(await PickFilesAsync());list.Text=string.Join(Environment.NewLine,sources);}));sourceActions.Children.Add(Button(T("添加文件夹","Add folder"),async(_,_)=>{var f=await PickFolderAsync();if(f!=null)sources.Add(f);list.Text=string.Join(Environment.NewLine,sources);}));panel.Children.Add(sourceActions);
        var formats=new[]{"7z","zip","tar","zst","lz4"};var defaultFormat=UserSettings.NormalizeFormat(settings.DefaultFormat);
        var output=Input(T("保存为","Save as"),System.IO.Path.Combine(ShellPaths.SuggestedFolder(sources),ShellPaths.SuggestedFileName(sources,defaultFormat)));panel.Children.Add(output);
        panel.Children.Add(Button(T("选择保存文件夹","Choose folder"),async(_,_)=>{var path=await PickFolderAsync();if(path!=null)output.Text=System.IO.Path.Combine(path,System.IO.Path.GetFileName(output.Text));}));
        var format=new ComboBox{Header=T("格式","Format"),ItemsSource=formats,SelectedIndex=Math.Max(0,Array.IndexOf(formats,defaultFormat)),HorizontalAlignment=HorizontalAlignment.Stretch};
        var volumes=new VolumeSizeField();
        var method=new ComboBox{Header=T("压缩方法","Compression method"),HorizontalAlignment=HorizontalAlignment.Stretch};
        var level=new ComboBox{Header=T("压缩级别","Compression level"),ItemsSource=new[]{T("标准","Normal"),T("更快","Faster"),T("更小","Smaller")},SelectedIndex=0,HorizontalAlignment=HorizontalAlignment.Stretch};
        void UpdateMethods(){var code=formats[format.SelectedIndex];var choices=CompressionOptions.For(code);method.ItemsSource=choices;var preferred=CompressionOptions.Default(settings,code);method.SelectedIndex=Math.Max(0,choices.ToList().FindIndex(item=>item.Value==preferred));method.IsEnabled=choices.Count>0;}
        panel.Children.Add(format);panel.Children.Add(method);panel.Children.Add(level);panel.Children.Add(volumes.View);
        var secret=new PasswordBox{Header=T("密码（可选）","Password (optional)"),PasswordRevealMode=PasswordRevealMode.Peek};var encrypt=new CheckBox{Content=T("加密文件名（仅 7z）","Encrypt file names (7z only)"),IsEnabled=false};
        var streamHint=Text(T("Zstandard / LZ4 每次压缩一个文件；文件夹或多个文件请先打包为 TAR。","Zstandard / LZ4 compress one file; pack folders or multiple files into TAR first."),12);panel.Children.Add(streamHint);
        void UpdateFormatState(){volumes.SetFormat(formats[format.SelectedIndex]);var noPassword=format.SelectedIndex>=2;if(noPassword)secret.Password="";secret.IsEnabled=!noPassword;level.IsEnabled=format.SelectedIndex!=2;method.IsEnabled=format.SelectedIndex<2;streamHint.Visibility=format.SelectedIndex>=3?Visibility.Visible:Visibility.Collapsed;encrypt.IsEnabled=format.SelectedIndex==0&&secret.Password.Length>0;if(!encrypt.IsEnabled)encrypt.IsChecked=false;}
        secret.PasswordChanged+=(_,_)=>UpdateFormatState();format.SelectionChanged+=(_,_)=>{output.Text=formats[format.SelectedIndex] is "zst" or "lz4"?System.IO.Path.Combine(System.IO.Path.GetDirectoryName(output.Text)??"",ShellPaths.SuggestedFileName(sources,formats[format.SelectedIndex])):System.IO.Path.ChangeExtension(output.Text,format.SelectedItem.ToString());UpdateMethods();UpdateFormatState();};panel.Children.Add(secret);panel.Children.Add(encrypt);UpdateMethods();UpdateFormatState();
        var error=Text("",12);error.Foreground=new SolidColorBrush(Colors.Firebrick);panel.Children.Add(error);
        long volumeSize=0;
        var dialog=Dialog(T("新建压缩包","New archive"),new ScrollViewer{Content=panel,MaxHeight=560,MinWidth=480},T("开始压缩","Create"));dialog.PrimaryButtonClick+=(_,e)=>{try{if(sources.Count==0||string.IsNullOrWhiteSpace(output.Text))throw new ArgumentException(T("请选择来源并填写输出路径。","Choose sources and an output path."));if(format.SelectedIndex>=3&&(sources.Count!=1||!File.Exists(sources[0])))throw new ArgumentException(T("Zstandard 和 LZ4 每次压缩一个文件；多个文件请先打包为 TAR。","Zstandard and LZ4 compress one file; pack multiple files into TAR first."));volumeSize=volumes.Value;ArchiveVolumes.Validate(output.Text,formats[format.SelectedIndex],volumeSize);}catch(Exception ex){error.Text=ex.Message;e.Cancel=true;}};
        if(await ShowDialogAsync(dialog)!=ContentDialogResult.Primary)return;
        var target=output.Text;var inputs=sources.ToArray();var kind=format.SelectedItem.ToString()!;var compression=level.SelectedIndex switch{1=>1,2=>9,_=>5};var key=secret.Password;var header=encrypt.IsChecked==true;var selectedMethod=(method.SelectedItem as CompressionChoice)?.Value;
        QueueJob(T("压缩 ","Compress ")+System.IO.Path.GetFileName(target),ArchiveVolumes.FirstPath(target,volumeSize),async(p,ct)=>{await engine.CreateAsync(target,inputs,kind,compression,key,header,selectedMethod,p,ct,volumeSize);RememberPassword(ArchiveVolumes.FirstPath(target,volumeSize),key);});
    }
    private async Task ExtractDialogAsync(IReadOnlyList<ArchiveEntry> selected,bool wholeArchive=false)
    {
        if(archive==null||selected.Count==0){Notify(T("没有可以解压的条目。","Nothing to extract."));return;}
        var currentArchive=archive;var chosen=selected.ToArray();var key=password;
        var recycle=wholeArchive&&UserSettings.Load().RecycleArchiveAfterExtraction;
        var panel=Stack(14);panel.Children.Add(Text($"{System.IO.Path.GetFileName(currentArchive)} · {T(chosen.Length+" 项",chosen.Length+" items")}"));
        var destination=Input(T("目标目录","Destination folder"),System.IO.Path.Combine(System.IO.Path.GetDirectoryName(currentArchive)!,ShellPaths.ArchiveStem(currentArchive)));panel.Children.Add(destination);
        panel.Children.Add(Button(T("选择文件夹","Choose folder"),async(_,_)=>{var path=await PickFolderAsync();if(path!=null)destination.Text=path;}));
        var conflict=new ComboBox{Header=T("遇到同名文件","On name conflict"),ItemsSource=new[]{T("自动重命名，保留两者","Rename, keep both"),T("跳过已有文件","Skip existing files"),T("替换已有文件","Replace existing files")},SelectedIndex=0,HorizontalAlignment=HorizontalAlignment.Stretch};panel.Children.Add(conflict);
        if(recycle)panel.Children.Add(Text(ArchiveRecycleSource.EnabledHint,12));
        var note=Text("",12);panel.Children.Add(note);
        var dialog=Dialog(T("解压到","Extract to"),new ScrollViewer{Content=panel,MaxHeight=560,MinWidth=480},T("开始解压","Start extraction"));
        dialog.PrimaryButtonClick+=(_,e)=>{if(string.IsNullOrWhiteSpace(destination.Text)){e.Cancel=true;note.Text=T("请输入目标目录。","Enter a destination folder.");}};
        if(await ShowDialogAsync(dialog)!=ContentDialogResult.Primary)return;
        if(conflict.SelectedIndex==2)
        {
            var confirm=Dialog(T("替换同名文件？","Replace existing files?"),Text(T($"目标目录中的同名文件将被替换：\n{destination.Text}",$"Files with the same name in the destination will be replaced:\n{destination.Text}")),T("替换并解压","Replace and extract"));confirm.DefaultButton=ContentDialogButton.Close;
            if(await ShowDialogAsync(confirm)!=ContentDialogResult.Primary)return;
        }
        if(chosen.Any(e=>e.Encrypted)&&string.IsNullOrEmpty(key)){key=await AskPasswordAsync(currentArchive);if(key==null)return;password=key;}
        var target=destination.Text;var policy=(ConflictPolicy)conflict.SelectedIndex;
        var name=T("解压 ","Extract ")+System.IO.Path.GetFileName(currentArchive)+T($" · {chosen.Length} 项",$" · {chosen.Length} items");
        QueueJobWithWarning(name,target,async(progress,cancellation)=>
        {
            using var source=recycle?new ArchiveRecycleSource(currentArchive):null;
            var currentKey=key;
            var incorrectPassword=false;
            while(true)
            {
                try
                {
                    var items=source!=null?await engine.ListAsync(currentArchive,currentKey,cancellation):chosen;
                    var result=await engine.ExtractAsync(currentArchive,items,target,policy,currentKey,progress,cancellation,checkRecycleEligibility:source!=null);
                    if(string.Equals(archive,currentArchive,StringComparison.OrdinalIgnoreCase))password=currentKey;
                    RememberPassword(currentArchive,currentKey);
                    return !incorrectPassword&&source!=null&&result.CanRecycleSource
                        ?await CompleteArchiveRecycleAsync(currentArchive,source,cancellation):null;
                }
                catch(ArchivePasswordException)
                {
                    var incorrect=currentKey!=null;
                    if(incorrect){incorrectPassword=true;ForgetPassword(currentArchive);}
                    currentKey=await AskPasswordAsync(currentArchive,incorrect,true);
                    if(currentKey==null)throw new OperationCanceledException(cancellation);
                }
            }
        },extractionFeedbackArchive:currentArchive);
    }
    private async Task<string?> CompleteArchiveRecycleAsync(string path,ArchiveRecycleSource source,CancellationToken cancellation)
    {
        if(!await source.TryRecycleAsync(cancellation))
        {
            cancellation.ThrowIfCancellationRequested();
            return source.FailureMessage;
        }
        if(string.Equals(archive,path,StringComparison.OrdinalIgnoreCase))
        {
            archiveMetadataCancellation?.Cancel();++archiveMetadataReadVersion;
            archive=null;password=null;entries=[];Title="New7z";
            if(page=="archive")ShowArchive();
        }
        return null;
    }
    private async Task AddToArchiveAsync()
    {
        if(archive==null)return;
        if(!ArchiveEngine.SupportsUpdate(archive)){Notify(T("当前只支持修改 7z 和 ZIP 压缩包。","Only 7z and ZIP archives can be modified."),InfoBarSeverity.Warning);return;}
        var sources=new List<string>();
        var panel=Stack(14);
        panel.Children.Add(Text(T($"添加到 {System.IO.Path.GetFileName(archive)} · {(folder.Length==0?"根目录":folder)}",$"Add to {System.IO.Path.GetFileName(archive)} · {(folder.Length==0?"root":folder)}"),12));
        var summary=Text(T("还没有选择文件。","No files selected yet."),12);summary.TextWrapping=TextWrapping.Wrap;panel.Children.Add(summary);
        var rows=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};
        rows.Children.Add(Button(T("添加文件","Add files"),async(_,_)=>{var picked=await PickFilesAsync();if(picked.Count>0){sources.AddRange(picked);summary.Text=string.Join(Environment.NewLine,sources);}}));
        rows.Children.Add(Button(T("添加文件夹","Add folder"),async(_,_)=>{var picked=await PickFolderAsync();if(picked!=null){sources.Add(picked);summary.Text=string.Join(Environment.NewLine,sources);}}));
        panel.Children.Add(rows);
        var error=Text("",12);error.Foreground=new SolidColorBrush(Colors.Firebrick);panel.Children.Add(error);
        var dialog=Dialog(T("向压缩包添加文件","Add files to archive"),new ScrollViewer{Content=panel,MaxHeight=520,MinWidth=480},T("添加","Add"));
        dialog.PrimaryButtonClick+=(_,e)=>{if(sources.Count==0){error.Text=T("请先选择文件或文件夹。","Choose files or folders first.");e.Cancel=true;}};
        if(await ShowDialogAsync(dialog)!=ContentDialogResult.Primary)return;
        await AddSourcesAsync(sources);
    }
    private async Task AddSourcesAsync(IReadOnlyList<string> sources)
    {
        if(archive==null||sources.Count==0)return;
        var current=archive;
        if(!ArchiveEngine.SupportsUpdate(current)){Notify(T("当前只支持修改 7z 和 ZIP 压缩包。","Only 7z and ZIP archives can be modified."),InfoBarSeverity.Warning);return;}
        IReadOnlyList<SourceItem> additions;
        try{additions=ArchiveEngine.ExpandSources(sources,folder);}catch(Exception ex){Notify(ex.Message,InfoBarSeverity.Error);return;}
        if(additions.Count==0){Notify(T("没有可以添加的文件。","Nothing to add."));return;}
        var existing=new Dictionary<string,ArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach(var entry in entries)existing.TryAdd(entry.NormalizedPath,entry);
        var conflicts=additions.Select(a=>a.Name).Where(existing.ContainsKey).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if(conflicts.Count>0)
        {
            var preview=string.Join(Environment.NewLine,conflicts.Take(10));
            var more=conflicts.Count>10?T($"\n…共 {conflicts.Count} 项",$"\n…{conflicts.Count} items in total"):"";
            var confirm=Dialog(T("替换压缩包内的同名条目？","Replace entries with the same name?"),Text(T($"压缩包中已存在以下同名条目，继续将用新文件替换：\n\n{preview}{more}",$"These entries already exist and will be replaced:\n\n{preview}{more}")),T("替换并添加","Replace and add"));
            confirm.DefaultButton=ContentDialogButton.Close;
            if(await ShowDialogAsync(confirm)!=ContentDialogResult.Primary)return;
        }
        var key=await EnsurePasswordAsync();
        if(key is null)return;
        var approved=new HashSet<string>(conflicts,StringComparer.OrdinalIgnoreCase);
        var additionsSnapshot=additions.ToArray();
        QueueJob(T("添加文件 ","Add files ")+System.IO.Path.GetFileName(current),current,async(p,ct)=>
        {
            // Re-read the archive so removal indexes match the current file, not the earlier listing.
            var fresh=await engine.ListAsync(current,key,ct);
            var freshByPath=new Dictionary<string,ArchiveEntry>(StringComparer.OrdinalIgnoreCase);
            foreach(var entry in fresh)freshByPath.TryAdd(entry.NormalizedPath,entry);
            var currentConflicts=additionsSnapshot.Select(a=>a.Name).Where(freshByPath.ContainsKey).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if(currentConflicts.Exists(name=>!approved.Contains(name)))throw new IOException(T("压缩包内容已在外部发生变化，请重新添加。","The archive changed outside New7z. Add the files again."));
            var remove=new List<uint>();
            foreach(var name in currentConflicts)
            {
                var entry=freshByPath[name];var prefix=entry.NormalizedPath+"/";
                foreach(var item in fresh)
                    if((item.NormalizedPath==entry.NormalizedPath||item.NormalizedPath.StartsWith(prefix,StringComparison.Ordinal))&&!remove.Contains(item.Index))remove.Add(item.Index);
            }
            await engine.ModifyAsync(current,remove,additionsSnapshot,key,p,ct);
        },false,ReloadArchiveAsync);
    }
    private async Task DeleteSelectedAsync()
    {
        if(archive==null)return;
        if(!ArchiveEngine.SupportsUpdate(archive)){Notify(T("当前只支持修改 7z 和 ZIP 压缩包。","Only 7z and ZIP archives can be modified."),InfoBarSeverity.Warning);return;}
        var selected=SelectedEntries().Where(e=>e.Index!=uint.MaxValue).ToList();
        if(selected.Count==0){Notify(T("请先选择要删除的文件或文件夹。","Select files or folders to delete."));return;}
        var preview=string.Join(Environment.NewLine,selected.Take(10).Select(e=>e.NormalizedPath));
        var more=selected.Count>10?T($"\n…共 {selected.Count} 项",$"\n…{selected.Count} items in total"):"";
        var confirm=Dialog(T("删除压缩包内的条目？","Delete entries from the archive?"),Text(T($"将从 {System.IO.Path.GetFileName(archive)} 删除 {selected.Count} 项：\n\n{preview}{more}\n\n压缩包会被重新生成，删除的内容不会进入回收站，也无法撤销。",$"Delete {selected.Count} items from {System.IO.Path.GetFileName(archive)}:\n\n{preview}{more}\n\nThe archive will be rewritten; deleted content does not go to the Recycle Bin and cannot be undone.")),T("删除","Delete"));
        confirm.DefaultButton=ContentDialogButton.Close;
        if(await ShowDialogAsync(confirm)!=ContentDialogResult.Primary)return;
        var key=await EnsurePasswordAsync();
        if(key is null)return;
        var current=archive;var paths=selected.Select(e=>e.NormalizedPath).Distinct(StringComparer.Ordinal).ToArray();
        QueueJob(T("删除条目 ","Delete entries ")+System.IO.Path.GetFileName(current),current,async(p,ct)=>
        {
            // Resolve the selected paths against a fresh listing so a changed archive is never
            // rewritten with stale entry indexes.
            var fresh=await engine.ListAsync(current,key,ct);
            var lookup=new Dictionary<string,uint>(StringComparer.Ordinal);
            foreach(var entry in fresh)lookup.TryAdd(entry.NormalizedPath,entry.Index);
            var indices=new List<uint>();
            foreach(var path in paths)
            {
                if(!lookup.TryGetValue(path,out var index))throw new IOException(T("压缩包内容已在外部发生变化，请重新打开后再删除。","The archive changed outside New7z. Reopen it and try again."));
                indices.Add(index);
            }
            await engine.ModifyAsync(current,indices,[],key,p,ct);
        },false,ReloadArchiveAsync);
    }
    private async Task CopySelectedAsync()
    {
        if(archive==null||page!="archive"||fileList==null)return;
        // Copy in the order the rows are shown, not the order the user clicked them.
        var rows=fileList.Items.OfType<ArchiveRow>().Where(row=>fileList.SelectedItems.Contains(row)).ToList();
        if(rows.Count==0){Notify(T("请先选择要复制的文件或文件夹。","Select files or folders to copy first."));return;}
        var selected=ExpandSelectedEntries(rows.Select(row=>row.Entry));
        if(selected.Count==0){Notify(T("选中的内容为空，没有可以复制的文件。","The selection is empty; there is nothing to copy."));return;}
        if(selected.Any(entry=>entry.IsLink)){Notify(T("暂不支持复制链接条目。","Link entries cannot be copied yet."),InfoBarSeverity.Warning);return;}
        var currentArchive=archive;
        var key=await EnsurePasswordAsync();
        if(key is null)return;
        var tempRoot=System.IO.Path.Combine(SharedShellStorage.TempFolder,"New7z-copy-"+Guid.NewGuid().ToString("N"));
        string[] rootPaths;
        try
        {
            SharedShellStorage.EnsureNoReparse(tempRoot);
            Directory.CreateDirectory(tempRoot);
            var outputs=ArchiveEngine.ResolveOutputs(tempRoot,selected);
            // Keyed by archive path: table rows for implicit folders share the same sentinel index.
            var outputByPath=new Dictionary<string,string>(StringComparer.Ordinal);
            for(var i=0;i<selected.Count;i++)outputByPath[selected[i].NormalizedPath]=outputs[i];
            rootPaths=rows.Select(row=>outputByPath.TryGetValue(row.Entry.NormalizedPath,out var output)?output:ArchiveEngine.ResolveOutput(tempRoot,row.Entry.NormalizedPath)).ToArray();
        }
        catch(Exception ex){Notify(ex.Message,InfoBarSeverity.Error);return;}
        var label=rows.Count==1?rows[0].Name:T($"{rows.Count} 个项目",$"{rows.Count} items");
        void Discard()=>_=Task.Run(()=>{try{if(Directory.Exists(tempRoot))Directory.Delete(tempRoot,true);}catch{};});
        var queued=QueueJob(T("复制到剪贴板 ","Copy to clipboard ")+label,tempRoot,async(progress,cancellation)=>
        {
            await engine.ExtractAsync(currentArchive,selected,tempRoot,ConflictPolicy.Rename,key,progress,cancellation);
            await SetClipboardFilesAsync(rootPaths);
        },false,ended:job=>{if(!job.Succeeded)Discard();});
        if(!queued)Discard();
    }
    // Explorer pastes a file list from CF_HDROP, so the clipboard carries the extracted files.
    // Flush keeps them available if New7z exits before the paste.
    private async Task SetClipboardFilesAsync(IReadOnlyList<string> paths)
    {
        var items=new List<IStorageItem>(paths.Count);
        foreach(var path in paths)
            items.Add(Directory.Exists(path)?await StorageFolder.GetFolderFromPathAsync(path):(IStorageItem)await StorageFile.GetFileFromPathAsync(path));
        if(items.Count==0)throw new IOException(T("没有可以复制的文件。","There is nothing to copy."));
        var package=new DataPackage{RequestedOperation=DataPackageOperation.Copy};
        package.SetStorageItems(items);
        // Clipboard access belongs on the window's dispatcher; another app can also hold it briefly.
        var completion=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if(!DispatcherQueue.TryEnqueue(async()=>
        {
            for(var attempt=0;;attempt++)
            {
                try{Clipboard.SetContent(package);Clipboard.Flush();completion.TrySetResult();return;}
                catch(COMException) when(attempt<4){await Task.Delay(120);}
                catch(Exception ex){completion.TrySetException(ex);return;}
            }
        }))completion.TrySetException(new IOException(T("无法写入剪贴板。","The clipboard could not be updated.")));
        await completion.Task;
    }
    private static bool IsControlDown()=>(Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)&Windows.UI.Core.CoreVirtualKeyStates.Down)!=0;
    private void SelectAllRows()
    {
        if(fileList==null)return;
        fileList.SelectAll();
    }
    // Rewriting an archive reads every kept entry, so an encrypted archive needs the password up front.
    // Returns null only when the user cancelled; an empty string means no password is needed.
    private async Task<string?> EnsurePasswordAsync()
    {
        if(entries.Any(e=>e.Encrypted)&&string.IsNullOrEmpty(password)){var key=await AskPasswordAsync(archive);if(key==null)return null;password=key;}
        return password??"";
    }
    private async Task ReloadArchiveAsync()
    {
        if(archive==null)return;
        var current=archive;var version=openVersion;var key=password;
        try
        {
            var metadataMask=ArchiveMetadataMask();var refreshed=await engine.ListAsync(current,key,default,metadataMask);
            if(current!=archive||version!=openVersion)return;
            entries=refreshed;loadedArchiveMetadataMask=metadataMask;
            if(folder.Length>0&&!entries.Any(e=>e.NormalizedPath.StartsWith(folder+"/",StringComparison.Ordinal)))folder="";
            if(page=="archive")ShowArchive();
        }
        catch(ArchivePasswordException){Notify(T("压缩包现在需要密码，请重新打开。","The archive now requires a password. Reopen it."),InfoBarSeverity.Warning);}
        catch(Exception ex){Notify(ex.Message,InfoBarSeverity.Error);}
    }
    private void UpdateDragOver(DragEventArgs e)
    {
        if(dragData!=null){e.AcceptedOperation=DataPackageOperation.None;return;}
        if(e.DataView.Contains(StandardDataFormats.StorageItems))e.AcceptedOperation=DataPackageOperation.Copy;
    }
    private async void FileListDragItemsStarting(object sender,DragItemsStartingEventArgs e)
    {
        if(dragVerificationReport!=null)File.AppendAllText(dragVerificationReport+".trace","Starting items="+e.Items.Count+" page="+page+" archive="+(archive!=null)+" preview="+previewOpen+Environment.NewLine);
        if(dragData!=null||archive==null||page!="archive"||previewOpen){e.Cancel=true;return;}
        var rows=e.Items.OfType<ArchiveRow>().Select(row=>row.Entry).ToArray();
        if(rows.Length==0){e.Cancel=true;return;}
        if(dragVerificationTextOnly){e.Data.SetText("New7z drag baseline");e.Data.RequestedOperation=DataPackageOperation.Copy;return;}
        try
        {
            if(entries.Any(entry=>entry.Encrypted)&&string.IsNullOrEmpty(password))
            {
                e.Cancel=true;
                if(await EnsurePasswordAsync()!=null)Notify(T("密码已确认，请重新拖动条目。","Password confirmed. Drag the item again."),InfoBarSeverity.Informational);
                return;
            }
            var selected=ExpandSelectedEntries(rows);
            if(selected.Count==0){e.Cancel=true;return;}
            dragJob=new ArchiveJob(T("拖动解压 ","Drag extract ")+string.Join(", ",rows.Select(r=>r.Name)),T("等待目标接收文件","Waiting for the drop target to request files"));
            dragJob.Cancelable=false;
            dragJob.Status=T("等待目标接收文件…","Waiting for the drop target…");jobs.Insert(0,dragJob);
            dragTemp=System.IO.Path.Combine(SharedShellStorage.TempFolder,"New7z-drag-"+Guid.NewGuid().ToString("N"));
            SharedShellStorage.EnsureNoReparse(dragTemp);
            var package=WinRT.MarshalInspectable<DataPackage>.FromManaged(e.Data);
            try{dragData=engine.CreateDragData(package,archive,selected,rows,dragTemp,Hwnd,password);}
            finally{System.Runtime.InteropServices.Marshal.Release(package);}
            e.Data.RequestedOperation=DataPackageOperation.Copy;
            e.Data.Properties.Title=rows.Length==1?rows[0].Name:T($"{rows.Length} 个项目",$"{rows.Length} items");
            if(dragVerificationReport!=null)File.AppendAllText(dragVerificationReport+".trace","Formats="+string.Join("|",e.Data.GetView().AvailableFormats)+Environment.NewLine);
            StatusText.Text=T("拖动以解压；松开鼠标后开始。","Drag to extract; extraction starts on release.");
        }
        catch(Exception ex)
        {
            e.Cancel=true;
            if(archive is { } sourceArchive)Notify(ex.Message,InfoBarSeverity.Error,T("反馈解压问题","Report extraction issue"),()=>_ = ReportExtractionFailureAsync(sourceArchive,ex.Message,ex.HResult));
            else Notify(ex.Message,InfoBarSeverity.Error);
            FinishArchiveDrag();
        }
    }
    private void FileListDragItemsCompleted(ListViewBase sender,DragItemsCompletedEventArgs e)
    {
        if(dragVerificationReport!=null)File.AppendAllText(dragVerificationReport+".trace","Completed="+e.DropResult+Environment.NewLine);
        var completedDrag=dragData;if(completedDrag==null)return;
        try
        {
            completedDrag.ThrowIfFailed();
            var accepted=e.DropResult!=DataPackageOperation.None||completedDrag.WasTransferred;
            if(dragJob!=null){if(accepted)CompleteJob(dragJob);else{dragJob.Active=false;dragJob.Percent=0;dragJob.Status=T("已取消","Cancelled");}}
            Notify(accepted?T("目标已接收拖动内容。","The target received the dragged items."):T("拖动已取消，没有目标接收内容。","The drag was cancelled; no target accepted the items."),accepted?InfoBarSeverity.Success:InfoBarSeverity.Informational);
        }
        catch(ArchivePasswordException){if(dragJob!=null){dragJob.Active=false;dragJob.Status=T("失败：密码不正确","Failed: incorrect password");}password=null;Notify(T("密码不正确，请重新拖动并输入正确密码。","The password was incorrect. Drag again and enter the correct password."),InfoBarSeverity.Warning);}
        catch(OperationCanceledException){if(dragJob!=null){dragJob.Active=false;dragJob.Status=T("已取消","Cancelled");}Notify(T("拖动解压已取消。","Drag extraction was cancelled."),InfoBarSeverity.Informational);}
        catch(Exception ex)
        {
            if(dragJob!=null){dragJob.Active=false;dragJob.Status=T("失败：","Failed: ")+ex.Message;}
            if(archive is { } sourceArchive)Notify(ex.Message,InfoBarSeverity.Error,T("反馈解压问题","Report extraction issue"),()=>_ = ReportExtractionFailureAsync(sourceArchive,ex.Message,ex.HResult));
            else Notify(ex.Message,InfoBarSeverity.Error);
        }
        finally{FinishArchiveDrag();}
    }
    private void FinishArchiveDrag()
    {
        if(dragVerificationReport!=null)File.AppendAllText(dragVerificationReport+".trace",engine.GetDragDiagnostics()+Environment.NewLine);
        var transferred=dragData?.WasTransferred==true;
        dragData?.Dispose();dragData=null;
        dragJob=null;
        // A completed drop is still being copied by the target, and a large folder can
        // take longer than any timer; keep the extracted files and let the next launch
        // remove stale drag caches. Only a cancelled drag has nothing to copy.
        if(dragTemp!=null){if(!transferred){try{if(Directory.Exists(dragTemp))Directory.Delete(dragTemp,true);}catch{}}dragTemp=null;}
        StatusText.Text="";
    }
    private bool QueueJob(string name,string destination,Func<IProgress<EngineProgress>,CancellationToken,Task> operation,bool openTasks=true,Func<Task>? completed=null,Action<ArchiveJob>? ended=null,string? extractionFeedbackArchive=null)
        =>QueueJobWithWarning(name,destination,async(progress,cancellation)=>{await operation(progress,cancellation);return null;},openTasks,completed,ended,extractionFeedbackArchive);
    private bool QueueJobWithWarning(string name,string destination,Func<IProgress<EngineProgress>,CancellationToken,Task<string?>> operation,bool openTasks=true,Func<Task>? completed=null,Action<ArchiveJob>? ended=null,string? extractionFeedbackArchive=null)
    {
        if(installingUpdate){Notify(T("正在准备安装更新，请稍后重试。","An update is being prepared. Try again afterwards."),InfoBarSeverity.Warning);return false;}
        IDisposable activity;
        try{activity=ArchiveActivity.BeginTask();}catch(Exception ex){Notify(ex.Message,InfoBarSeverity.Warning);return false;}
        var job=new ArchiveJob(name,destination);job.Status=T("等待中","Waiting");
        job.Retry=()=>{if(!job.Active&&QueueJobWithWarning(name,destination,operation,openTasks,completed,ended,extractionFeedbackArchive)){jobs.Remove(job);if(page=="tasks")ShowTasks();}};
        jobs.Insert(0,job);if(openTasks)SelectPage("tasks");
        _=Run();return true;
        async Task Run()
        {
            var acquired=false;
            try
            {
                await queue.WaitAsync(job.Cancellation.Token);acquired=true;job.Status=T("正在处理","Running");
                var elapsed=Stopwatch.StartNew();var last=Stopwatch.StartNew();
                var progress=new Progress<EngineProgress>(p=>
                {
                    if(!job.Active)return;
                    if(last.ElapsedMilliseconds<100&&p.Completed<p.Total)return;
                    last.Restart();job.Report(p,elapsed.Elapsed);
                });
                var warning=await operation(progress,job.Cancellation.Token);
                if(completed!=null){try{await completed();}catch(Exception ex){Notify(ex.Message,InfoBarSeverity.Error);}}
                CompleteJob(job);
                if(warning!=null)Notify(warning,InfoBarSeverity.Warning);
                else Notify(T(name+" 已完成。",name+" completed."),InfoBarSeverity.Success);
            }
            catch(OperationCanceledException){job.Cancelled=true;job.Status=T("已取消","Cancelled");job.Active=false;}
            catch(Exception ex)
            {
                job.Status=T("失败：","Failed: ")+ex.Message;job.Active=false;
                if(extractionFeedbackArchive!=null)Notify(ex.Message,InfoBarSeverity.Error,T("反馈解压问题","Report extraction issue"),()=>_ = ReportExtractionFailureAsync(extractionFeedbackArchive,ex.Message,ex.HResult));
                else Notify(ex.Message,InfoBarSeverity.Error);
            }
            finally
            {
                activity.Dispose();if(acquired)queue.Release();
                ended?.Invoke(job);
                StatusText.Text=jobs.Any(j=>j.CanCancel)?T("有任务正在处理或排队","Tasks are running or queued"):"";
            }
        }
    }
    private void CompleteJob(ArchiveJob job)
    {
        job.Succeeded=true;job.Active=false;job.Percent=100;job.Status=T("已完成","Completed");
        jobs.Remove(job);UpdateTasksEmptyState();
    }
    private void UpdateTasksEmptyState()
    {
        if(tasksEmptyCard!=null)tasksEmptyCard.Visibility=jobs.Count==0&&sharedTaskViews.Count==0?Visibility.Visible:Visibility.Collapsed;
        UpdateTaskClearState();
    }
    private bool HasEndedTasks()=>sharedHasEnded||jobs.Any(job=>!job.Active);
    private void UpdateTaskClearState()
    {
        if(clearTaskHistoryButton!=null)clearTaskHistoryButton.IsEnabled=HasEndedTasks();
    }
    private async Task ClearEndedTasksAsync()
    {
        if(!HasEndedTasks())return;
        var dialog=Dialog(T("清空已完成任务？","Clear completed tasks?"),Text(T("失败和取消的任务将被移除；正在运行或等待的任务不受影响，已生成的文件不会被删除。","Failed and cancelled tasks will be removed. Running or queued tasks are not affected, and generated files are not deleted.")),T("清空","Clear"));
        dialog.DefaultButton=ContentDialogButton.Close;
        if(await ShowDialogAsync(dialog)!=ContentDialogResult.Primary)return;
        foreach(var job in jobs.Where(job=>!job.Active).ToArray())jobs.Remove(job);
        lastBatchResults=null;
        SharedTaskStore.ClearEnded();await SharedTaskStore.FlushAsync();
        ShowTasks();
    }
    private void ShowTasks()
    {
        var content=Stack(18);var header=new Grid{ColumnSpacing=12};
        header.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});header.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        header.Children.Add(Text(T("任务中心","Tasks"),28,true));
        var clearHistory=Button(T("清空已完成任务","Clear completed tasks"),async(_,_)=>await ClearEndedTasksAsync());
        clearHistory.VerticalAlignment=VerticalAlignment.Center;
        ToolTipService.SetToolTip(clearHistory,T("移除失败和取消的任务，保留正在运行或等待的任务","Remove failed and cancelled tasks; running and queued tasks are kept"));
        Grid.SetColumn(clearHistory,1);header.Children.Add(clearHistory);
        content.Children.Add(header);content.Children.Add(Text(T("任务在后台排队运行，切换页面不会中断。","Tasks run in the background; switching pages does not interrupt them.")));
        var summary=lastBatchResults!=null?Text("",12):null;
        if(summary!=null)content.Children.Add(Card(new ScrollViewer{Content=summary,MaxHeight=180}));
        var emptyCard=Card(Text(T("当前没有任务。新建压缩或解压后，可在这里查看进度；成功完成的任务会自动移除。","No current tasks. Create or extract an archive to see progress here; successful tasks are removed automatically.")));
        emptyCard.Visibility=jobs.Count==0?Visibility.Visible:Visibility.Collapsed;content.Children.Add(emptyCard);
        var views=new List<(ArchiveJob Job,Action<ArchiveJob> Handler)>();
        foreach(var job in jobs)
        {
            var card=Stack(10);card.Children.Add(Text(job.Title,16,true));card.Children.Add(Text(job.Destination,12));
            var current=Text(job.CurrentItem,12);current.MinHeight=18;current.MaxLines=1;current.TextTrimming=TextTrimming.CharacterEllipsis;current.Opacity=0.65;card.Children.Add(current);
            var statusLine=new Grid();var status=Text(job.Status);statusLine.Children.Add(status);var percent=Text(job.PercentText,12);percent.HorizontalAlignment=HorizontalAlignment.Right;percent.Opacity=0.65;statusLine.Children.Add(percent);card.Children.Add(statusLine);
            var bar=new ProgressBar{Minimum=0,Maximum=100,Value=job.Percent,IsIndeterminate=job.Active&&job.Indeterminate};card.Children.Add(bar);
            var transfer=Text(job.TransferText,12);transfer.MinHeight=18;card.Children.Add(transfer);
            var actions=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};var cancel=Button(T("取消任务","Cancel task"),async(_,_)=>{var d=Dialog(T("取消任务？","Cancel this task?"),Text(T("已完成的文件将保留，当前未完成的临时文件会清理。","Completed files are kept; unfinished temporary files are cleaned up.")),T("取消任务","Cancel task"));d.DefaultButton=ContentDialogButton.Close;if(await ShowDialogAsync(d)==ContentDialogResult.Primary)job.Cancellation.Cancel();});cancel.IsEnabled=job.CanCancel;actions.Children.Add(cancel);
            var retry=Button(T("重试","Retry"),(_,_)=>job.Retry?.Invoke());retry.IsEnabled=!job.Active&&job.Retry!=null;retry.Visibility=job.Retry==null?Visibility.Collapsed:Visibility.Visible;actions.Children.Add(retry);
            ToolTipService.SetToolTip(retry,T("按原参数重试；同名文件按原冲突策略处理。","Retry with the original settings and conflict policy."));
            actions.Children.Add(Button(T("打开文件夹","Open folder"),(_,_)=>{var path=Directory.Exists(job.Destination)?job.Destination:System.IO.Path.GetDirectoryName(job.Destination);if(path!=null&&Directory.Exists(path)){var info=new ProcessStartInfo("explorer.exe"){UseShellExecute=false};info.ArgumentList.Add(path);Process.Start(info);}}));card.Children.Add(actions);var border=Card(card);content.Children.Add(border);
            void Refresh()
            {
                if(!jobs.Contains(job))
                {
                    content.Children.Remove(border);
                    foreach(var view in taskSubscriptions.Where(view=>ReferenceEquals(view.Job,job)).ToArray()){view.Job.Updated-=view.Handler;taskSubscriptions.Remove(view);}
                    UpdateTasksEmptyState();return;
                }
                status.Text=job.Status;percent.Text=job.PercentText;bar.Value=job.Percent;cancel.IsEnabled=job.CanCancel;
                current.Text=job.CurrentItem;transfer.Text=job.TransferText;bar.IsIndeterminate=job.Active&&job.Indeterminate;retry.IsEnabled=!job.Active&&job.Retry!=null;
                UpdateTaskClearState();
            }
            Action<ArchiveJob> handler=_=>DispatcherQueue.TryEnqueue(Refresh);views.Add((job,handler));
        }
        var sharedHost=Stack(12);content.Children.Add(sharedHost);
        ShowContent(new ScrollViewer{Content=content});
        batchSummaryText=summary;RefreshBatchSummary();
        sharedTaskHost=sharedHost;tasksEmptyCard=emptyCard;clearTaskHistoryButton=clearHistory;UpdateTaskClearState();
        foreach(var view in views){view.Job.Updated+=view.Handler;taskSubscriptions.Add(view);}
        RefreshSharedTaskCards();taskRefreshTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};taskRefreshTimer.Tick+=(_,_)=>RefreshSharedTaskCards();taskRefreshTimer.Start();
    }
    private readonly Dictionary<string,(Border Card,Action<SharedTask> Update)> sharedTaskViews=[];
    private bool refreshingSharedTasks;
    private async void RefreshSharedTaskCards()
    {
        if(sharedTaskHost==null||refreshingSharedTasks)return;
        var host=sharedTaskHost;refreshingSharedTasks=true;
        IReadOnlyList<SharedTask> tasks;
        try{tasks=await Task.Run(SharedTaskStore.ReadAll);}finally{refreshingSharedTasks=false;}
        if(!ReferenceEquals(host,sharedTaskHost))return;
        sharedHasEnded=tasks.Any(task=>SharedTaskStore.IsEndedStatus(task.Status));
        var ids=tasks.Select(t=>t.Id).ToHashSet();
        foreach(var id in sharedTaskViews.Keys.Where(id=>!ids.Contains(id)).ToArray()){host.Children.Remove(sharedTaskViews[id].Card);sharedTaskViews.Remove(id);}
        foreach(var shared in tasks)
        {
            if(sharedTaskViews.TryGetValue(shared.Id,out var view)&&host.Children.Contains(view.Card)){view.Update(shared);continue;}
            var card=Stack(8);var title=Text(shared.Title,16,true);var destination=Text(shared.Destination,12);card.Children.Add(title);card.Children.Add(destination);
            var current=Text("",12);current.MinHeight=18;current.MaxLines=1;current.TextTrimming=TextTrimming.CharacterEllipsis;card.Children.Add(current);
            var line=new Grid{ColumnSpacing=12};line.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});line.ColumnDefinitions.Add(new(){Width=new GridLength(52)});var status=Text("");line.Children.Add(status);var percent=Text("",12);percent.HorizontalAlignment=HorizontalAlignment.Right;Grid.SetColumn(percent,1);line.Children.Add(percent);card.Children.Add(line);
            var bar=new ProgressBar{Minimum=0,Maximum=100};card.Children.Add(bar);
            var border=Card(card);
            void Update(SharedTask value){title.Text=value.Title;destination.Text=value.Destination;current.Text=value.CurrentItem;status.Text=value.Status;percent.Text=$"{value.Percent:0}%";bar.Value=Math.Clamp(value.Percent,0,100);bar.IsIndeterminate=value.Percent<=0&&value.Status.Contains(T("正在","Running"),StringComparison.Ordinal);}
            sharedTaskViews[shared.Id]=(border,Update);host.Children.Add(border);Update(shared);
        }
        UpdateTasksEmptyState();
    }
    private static string NormalizeTheme(string theme)=>theme switch{"浅色" or "light"=>"light","深色" or "dark"=>"dark","系统" or "system"=>"system",_=>"system"};
    private void ApplyTheme()
    {
        var requested=NormalizeTheme(settings.Theme) switch{"light"=>ElementTheme.Light,"dark"=>ElementTheme.Dark,_=>ElementTheme.Default};
        Root.RequestedTheme=requested;
        WindowAppearance.ApplyCaptionButtons(AppWindow,requested==ElementTheme.Default?Root.ActualTheme:requested);
    }
    private void ApplyIcon(){try{var path=settings.IconPath??System.IO.Path.Combine(AppContext.BaseDirectory,"Assets/logo.png");BrandImage.Source=new BitmapImage(new Uri(path));}catch{settings.IconPath=null;}}
    private async Task<string> PickPngAsync(string prefix)
    {
        var picker=new FileOpenPicker();InitializeWithWindow.Initialize(picker,Hwnd);picker.FileTypeFilter.Add(".png");
        var file=await picker.PickSingleFileAsync();
        if(file==null)return "";
        var props=await file.GetBasicPropertiesAsync();
        if(props.Size>10*1024*1024)throw new IOException(T("图片不能超过 10 MiB。","The image must not exceed 10 MiB."));
        using var stream=await file.OpenReadAsync();
        var decoder=await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream);
        if(decoder.PixelWidth>4096||decoder.PixelHeight>4096)throw new IOException(T("图片尺寸不能超过 4096 × 4096。","The image must not exceed 4096 × 4096."));
        Directory.CreateDirectory(UserSettings.Folder);
        var target=System.IO.Path.Combine(UserSettings.Folder,prefix+"-"+Guid.NewGuid().ToString("N")+".png");
        File.Copy(file.Path,target);
        return target;
    }
    private static void DeleteCustomIcon(string? path)
    {
        if(path==null)return;
        try{if(path.StartsWith(UserSettings.Folder,StringComparison.OrdinalIgnoreCase)&&File.Exists(path))File.Delete(path);}catch{}
    }
    private void SetFormatPreview(Image preview,string ext)
    {
        try{var file=FormatIconPath(ext);preview.Source=File.Exists(file)?new BitmapImage(new Uri(file)):null;}catch{preview.Source=null;}
    }
    private async Task<bool> SyncExplorerIconsAsync()
    {
        if(AppEnvironment.IsPackaged)return false;
        try
        {
            if(!await ExplorerIcons.ApplyAsync(settings.FormatIconTheme,settings.FormatIcons))
            {
                Notify(T("应用内图标已保存，但资源管理器图标未同步。请在设置 → 文件关联中点击「注册 / 修复文件关联」后重试。","App icons were saved, but Explorer icons were not synced. Register / repair associations in Settings → File associations, then try again."),InfoBarSeverity.Warning);
                return false;
            }
            return true;
        }
        catch(Exception ex){Notify(T("应用内图标已保存，但资源管理器图标未同步：","App icons were saved, but Explorer icons were not synced: ")+ex.Message,InfoBarSeverity.Warning);return false;}
    }
    private void AddIconSettings(StackPanel panel)
    {
        var entryIcons=Stack(12);
        entryIcons.Children.Add(Text(T("压缩包内文件图标","Archive item icons"),18,true));
        entryIcons.Children.Add(Text(T("默认显示 Windows 当前关联的系统图标；也可切换为 New7z 自带的自定义文件类型图标。网格中的图片仍显示缩略图。","Use the icons associated with file types in Windows by default, or switch to New7z's custom file type icons. Images in grid view still show thumbnails."),12));
        var iconSource=new ComboBox{Header=T("图标来源","Icon source"),ItemsSource=new[]{T("Windows 系统图标","Windows system icons"),T("New7z 自定义图标","New7z custom icons")},SelectedIndex=settings.UseSystemArchiveEntryIcons?0:1,MinWidth=260};
        iconSource.SelectionChanged+=(_,_)=>
        {
            var next=iconSource.SelectedIndex==0;var previous=settings.UseSystemArchiveEntryIcons;if(next==previous)return;
            iconSource.IsEnabled=false;
            try{settings.UseSystemArchiveEntryIcons=next;settings.Save();}
            catch(Exception ex){settings.UseSystemArchiveEntryIcons=previous;iconSource.SelectedIndex=previous?0:1;Notify(ex.Message,InfoBarSeverity.Error);}
            finally{iconSource.IsEnabled=true;}
        };
        entryIcons.Children.Add(iconSource);panel.Children.Add(Card(entryIcons));

        var icon=Stack(12);
        icon.Children.Add(Text(T("应用内图标","App icon"),18,true));
        icon.Children.Add(Text(T("替换应用内品牌图标。不会修改 EXE、任务栏或系统文件关联。","Replace the brand icon inside the app. EXE, taskbar and file associations are not changed."),12));
        var preview=new Image{Width=96,Height=96,HorizontalAlignment=HorizontalAlignment.Left,Source=BrandImage.Source};
        icon.Children.Add(preview);
        void SaveBrandIcon(string? path)
        {
            var previous=settings.IconPath;
            settings.IconPath=path;
            try{settings.Save();}
            catch{settings.IconPath=previous;DeleteCustomIcon(path);throw;}
            ApplyIcon();preview.Source=BrandImage.Source;DeleteCustomIcon(previous);
        }
        var resetIcon=Button(T("恢复默认","Restore default"),(sender,_)=>
        {
            try{SaveBrandIcon(null);((Button)sender).IsEnabled=false;}
            catch(Exception ex){Notify(ex.Message,InfoBarSeverity.Error);}
        });
        resetIcon.IsEnabled=!string.IsNullOrWhiteSpace(settings.IconPath);
        icon.Children.Add(Button(T("替换 PNG 图标","Replace PNG icon"),async(_,_)=>
        {
            try
            {
                var target=await PickPngAsync("custom-icon");
                if(target.Length==0)return;
                SaveBrandIcon(target);
                resetIcon.IsEnabled=!string.IsNullOrWhiteSpace(settings.IconPath);
            }
            catch(Exception ex){Notify(ex.Message,InfoBarSeverity.Error);}
        }));
        icon.Children.Add(resetIcon);
        panel.Children.Add(Card(icon));

        var formats=Stack(12);var formatSettings=new UserControl{Content=formats};
        formats.Children.Add(Text(T("压缩文件图标","Archive icons"),18,true));
        formats.Children.Add(Text(AppEnvironment.IsPackaged
            ? T("替换「最近使用」等位置显示的格式图标。Microsoft Store 版本的资源管理器图标由安装包提供，不能在此修改。","Replace the format icons shown inside the app. Explorer icons in the Microsoft Store build are provided by the package and cannot be changed here.")
            : T("图标主题和单个格式的自定义 PNG 会同步到 New7z 的文件关联图标。资源管理器只有在对应格式的默认程序为 New7z 时才显示这些图标。","The icon theme and per-format custom PNGs are also applied to New7z file associations. Explorer shows them only when New7z is the default app for that format."),12));
        var theme=new ComboBox{Header=T("图标主题","Icon theme"),ItemsSource=new[]{T("默认图标","Default icons"),T("动物图标","Animal icons")},SelectedIndex=settings.FormatIconTheme=="animals"?1:0,MinWidth=240};
        theme.SelectionChanged+=async(_,_)=>
        {
            var next=theme.SelectedIndex==1?"animals":"default";
            if(next==settings.FormatIconTheme)return;
            formatSettings.IsEnabled=false;var previous=settings.FormatIconTheme;
            try{settings.FormatIconTheme=next;settings.Save();await SyncExplorerIconsAsync();RenderPage();}
            catch(Exception ex){settings.FormatIconTheme=previous;theme.SelectedIndex=previous=="animals"?1:0;Notify(ex.Message,InfoBarSeverity.Error);}
            finally{formatSettings.IsEnabled=true;}
        };
        formats.Children.Add(theme);
        var themePreview=new StackPanel{Orientation=Orientation.Horizontal,Spacing=6};
        foreach(var ext in FormatNames)
        {
            var file=ThemeIconPath(ext);
            if(File.Exists(file))themePreview.Children.Add(new Image{Width=32,Height=32,Source=new BitmapImage(new Uri(file))});
        }
        formats.Children.Add(themePreview);
        formats.Children.Add(Text(T("单个格式的自定义图标优先于主题；「恢复默认」会回到当前主题的图标。","A per-format custom icon takes priority over the theme; Restore default uses the theme icon."),12));
        formats.Children.Add(Button(T("选择默认应用","Choose default apps"),(_,_)=>OpenDefaultAppsSettings()));
        var additionalFormats=ArchiveFormats.FileExtensions
            .Select(extension=>ExplorerIcons.ArtworkName(extension[1..]))
            .Distinct()
            .Except(FormatNames)
            .Where(name=>File.Exists(ThemeIconPath(name)))
            .OrderBy(name=>name,StringComparer.Ordinal);
        foreach(var ext in FormatNames.Concat(additionalFormats))
        {
            var row=new Grid{ColumnSpacing=12};
            row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(40)});
            row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            row.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            row.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            var formatPreview=new Image{Width=32,Height=32,VerticalAlignment=VerticalAlignment.Center};
            SetFormatPreview(formatPreview,ext);
            row.Children.Add(formatPreview);
            var formatLabel=ext=="lzh"?"LZH / LHA":ext.ToUpperInvariant();
            var label=Text(formatLabel,14,true);label.VerticalAlignment=VerticalAlignment.Center;Grid.SetColumn(label,1);row.Children.Add(label);
            Button? reset=null;
            var replace=Button(T("替换","Replace"),async(_,_)=>
            {
                formatSettings.IsEnabled=false;var target="";var saved=false;
                try
                {
                    target=await PickPngAsync("custom-"+ext);if(target.Length==0)return;
                    if(!AppEnvironment.IsPackaged)await CustomFormatIcon.CreateAsync(target);
                    settings.FormatIcons.TryGetValue(ext,out var previous);settings.FormatIcons[ext]=target;
                    try{settings.Save();saved=true;}catch{if(previous==null)settings.FormatIcons.Remove(ext);else settings.FormatIcons[ext]=previous;throw;}
                    SetFormatPreview(formatPreview,ext);if(reset!=null)reset.IsEnabled=true;
                    var synced=await SyncExplorerIconsAsync();DeleteCustomIcon(previous);
                    // The in-app icon is already saved; Explorer can only show it when it owns the extension.
                    if(synced&&!ExplorerIcons.IsDefaultHandler(ext)&&(ext!="lzh"||!ExplorerIcons.IsDefaultHandler("lha")))
                        Notify(T($"{ext.ToUpperInvariant()} 的默认程序不是 New7z，资源管理器仍会显示其他程序的图标。设为默认应用后即可显示新图标。",$"{ext.ToUpperInvariant()} is not handled by New7z, so Explorer keeps another app's icon. Set New7z as the default app to show it."),InfoBarSeverity.Warning,T("设置默认应用","Set default app"),OpenDefaultAppsSettings);
                }
                catch(Exception ex){Notify(ex.Message,InfoBarSeverity.Error);}
                finally{if(!saved&&target.Length>0)DeleteCustomIcon(target);formatSettings.IsEnabled=true;}
            });
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(replace,T("替换 ","Replace ")+formatLabel+T(" 图标"," icon"));
            Grid.SetColumn(replace,2);row.Children.Add(replace);
            reset=Button(T("恢复默认","Restore default"),async(_,_)=>
            {
                formatSettings.IsEnabled=false;
                try
                {
                    if(settings.FormatIcons.Remove(ext,out var previous))
                    {
                        try{settings.Save();}catch{settings.FormatIcons[ext]=previous;throw;}
                        SetFormatPreview(formatPreview,ext);if(reset!=null)reset.IsEnabled=false;
                        await SyncExplorerIconsAsync();DeleteCustomIcon(previous);
                    }
                }
                catch(Exception ex){Notify(ex.Message,InfoBarSeverity.Error);}
                finally{formatSettings.IsEnabled=true;}
            });
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(reset,T("恢复 ","Restore ")+formatLabel+T(" 默认图标"," default icon"));
            reset.IsEnabled=settings.FormatIcons.ContainsKey(ext);
            Grid.SetColumn(reset,3);row.Children.Add(reset);
            formats.Children.Add(row);
        }
        panel.Children.Add(Card(formatSettings));
    }
    private void ShowSettings()
    {
        var panel=Stack(22);
        if(settingsCategory==null)ShowSettingsHub(panel);else ShowSettingsCategory(panel,settingsCategory);
        ShowContent(new ScrollViewer{Content=panel});
    }
    private void ShowSettingsHub(StackPanel panel)
    {
        panel.Children.Add(Text(T("设置","Settings"),28,true));
        panel.Children.Add(Text(T("选择要调整的设置类别。","Choose a category to adjust.")));
        var rows=Stack(8);
        foreach(var (category,glyph,title,description) in new[]{
            ("general","",T("常规","General"),T("语言、主题、解压、最近使用和更新","Language, theme, extraction, Recent and updates")),
            ("compression","",T("压缩","Compression"),T("默认压缩格式和压缩方法","Default archive format and compression method")),
            ("passwords","",T("密码管理","Password manager"),T("查看和删除已记住的压缩包密码","View and remove remembered archive passwords")),
            ("explorer","",T("右键菜单","Context menu"),T("资源管理器菜单命令和任务弹出窗口","Explorer menu commands and the task popup")),
            ("appearance","",T("外观与图标","Appearance and icons"),T("应用内品牌图标和压缩格式图标","In-app brand and archive format icons")),
            ("associations","",T("文件关联","File associations"),T("默认应用、打开方式和双击行为","Default apps, Open with and double-click")),
            ("about","",T("关于","About"),T("版本、许可和引擎信息","Version, license and engine"))})
            rows.Children.Add(SettingsCategoryRow(category,glyph,title,description));
        panel.Children.Add(rows);
    }
    private Button SettingsCategoryRow(string category,string glyph,string title,string description)
    {
        var content=new Grid{ColumnSpacing=16};
        content.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        content.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        content.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        content.Children.Add(new FontIcon{Glyph=glyph,FontSize=20,VerticalAlignment=VerticalAlignment.Center});
        var text=Stack(2);text.VerticalAlignment=VerticalAlignment.Center;
        text.Children.Add(Text(title,16,true));
        var detail=Text(description,12);detail.Opacity=0.65;text.Children.Add(detail);
        Grid.SetColumn(text,1);content.Children.Add(text);
        var chevron=new FontIcon{Glyph="",FontSize=12,VerticalAlignment=VerticalAlignment.Center};
        Grid.SetColumn(chevron,2);content.Children.Add(chevron);
        var row=new Button{Content=content,HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new Thickness(16,12,16,12),CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(1),Style=(Style)Application.Current.Resources["New7zCardButtonStyle"]};
        row.Click+=(_,_)=>{settingsCategory=category;RenderPage();};
        return row;
    }
    private void ShowSettingsCategory(StackPanel panel,string category)
    {
        var header=new StackPanel{Orientation=Orientation.Horizontal,Spacing=12,VerticalAlignment=VerticalAlignment.Center};
        var back=new Button{Content=new FontIcon{Glyph="",FontSize=14},Padding=new Thickness(10,8,10,8),CornerRadius=new CornerRadius(6)};
        ToolTipService.SetToolTip(back,T("返回设置","Back to settings"));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(back,T("返回设置","Back to settings"));
        back.Click+=(_,_)=>{settingsCategory=null;RenderPage();};
        header.Children.Add(back);header.Children.Add(Text(SettingsCategoryTitle(category),28,true));panel.Children.Add(header);
        switch(category)
        {
            case "general":AddGeneralSettings(panel);AddExtractionSettings(panel);AddUpdateSettings(panel);break;
            case "compression":AddCompressionSettings(panel);break;
            case "passwords":AddPasswordSettings(panel);break;
            case "explorer":AddExplorerSettings(panel);break;
            case "appearance":AddIconSettings(panel);break;
            case "associations":if(AppEnvironment.IsPackaged)AddPackagedAssociationSettings(panel);else AddAssociationSettings(panel);break;
            case "about":AddAboutSettings(panel);break;
        }
    }
    private static string SettingsCategoryTitle(string category)=>category switch
    {
        "general"=>T("常规","General"),
        "compression"=>T("压缩","Compression"),
        "passwords"=>T("密码管理","Password manager"),
        "explorer"=>T("右键菜单","Context menu"),
        "appearance"=>T("外观与图标","Appearance and icons"),
        "associations"=>T("文件关联","File associations"),
        _=>T("关于","About")
    };
    private void AddGeneralSettings(StackPanel panel)
    {
        var language=new ComboBox{Header=T("界面语言","Language"),ItemsSource=new[]{T("跟随系统","Follow system"),"简体中文","English"},SelectedIndex=Math.Max(0,Array.IndexOf(LanguageCodes,settings.Language)),MinWidth=240};
        language.SelectionChanged+=(_,_)=>{settings.Language=LanguageCodes[language.SelectedIndex];settings.Save();ApplyLanguage();SaveExplorerLanguage();RenderPage();};
        panel.Children.Add(Card(language));
        var theme=new ComboBox{Header=T("应用主题","Theme"),ItemsSource=new[]{T("跟随系统","System"),T("浅色","Light"),T("深色","Dark")},SelectedIndex=Math.Max(0,Array.IndexOf(ThemeCodes,NormalizeTheme(settings.Theme))),MinWidth=240};theme.SelectionChanged+=(_,_)=>{settings.Theme=ThemeCodes[theme.SelectedIndex];settings.Save();ApplyTheme();};panel.Children.Add(Card(theme));
        AddRecentSettings(panel);
    }
    private void AddAboutSettings(StackPanel panel)
    {
        var about=Stack(8);about.Children.Add(Text("New7z · "+typeof(App).Assembly.GetName().Version?.ToString(3),18,true));about.Children.Add(Text(T("MIT 开源许可","MIT open-source license"),14));about.Children.Add(Text(T("本地 7-Zip 26.05 完整格式引擎 · 不依赖系统安装 7-Zip\n支持 7z/ZIP/TAR 创建，其他格式读取按引擎能力处理。RAR 仅解压。\n预览为只读；首版图片最大 32 MiB，文本最大 2 MiB。","Local 7-Zip 26.05 engine · no separate 7-Zip installation needed\nCreates 7z/ZIP/TAR; other formats are read according to engine support. RAR is extract-only.\nPreview is read-only; images up to 32 MiB and text up to 2 MiB."),12));panel.Children.Add(Card(about));
    }
    private bool closingApproved;
    private async void OnClosing(AppWindow sender,AppWindowClosingEventArgs args)
    {
        if(closingApproved||!jobs.Any(j=>j.CanCancel)){RememberWindow();return;}args.Cancel=true;
        try{var d=Dialog(T("任务尚未完成","Tasks are still running"),Text(T("取消任务后退出？已完成输出会保留。","Cancel the tasks and exit? Completed output is kept.")),T("取消任务并退出","Cancel tasks and exit"));d.DefaultButton=ContentDialogButton.Close;if(await ShowDialogAsync(d)!=ContentDialogResult.Primary)return;foreach(var job in jobs.Where(j=>j.CanCancel))job.Cancellation.Cancel();while(jobs.Any(j=>j.CanCancel))await Task.Delay(100);closingApproved=true;RememberWindow();Close();}catch{args.Cancel=true;}
    }
    // Automation and verification launches must not read or write remembered window state.
    private static bool IsAutomationLaunch()=>Environment.GetCommandLineArgs().Skip(1).Any(arg=>arg.StartsWith("--verify")||arg.StartsWith("--measure")||arg.StartsWith("--show-row-menu"));
    private DispatcherTimer? windowSaveTimer;
    private void ScheduleRememberWindow()
    {
        if(AppWindow.Presenter is OverlappedPresenter presenter&&presenter.State==OverlappedPresenterState.Maximized){windowSaveTimer?.Stop();RememberWindow();return;}
        windowSaveTimer??=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(400)};
        windowSaveTimer.Stop();windowSaveTimer.Tick-=FlushRememberWindow;windowSaveTimer.Tick+=FlushRememberWindow;windowSaveTimer.Start();
    }
    private void FlushRememberWindow(object? sender,object e){windowSaveTimer?.Stop();RememberWindow();}
    private void RememberWindow()
    {
        if(IsAutomationLaunch())return;
        if(AppWindow.Presenter is OverlappedPresenter presenter&&presenter.State==OverlappedPresenterState.Maximized){settings.WindowMaximized=true;settings.Save();return;}
        settings.WindowMaximized=false;
        var scale=Root.XamlRoot?.RasterizationScale??1;if(scale<=0)scale=1;
        var width=(int)Math.Round(AppWindow.Size.Width/scale);var height=(int)Math.Round(AppWindow.Size.Height/scale);
        if(UserSettings.FitWindow(width,height,width,height) is not {} size)return;
        settings.WindowWidth=size.Width;settings.WindowHeight=size.Height;settings.Save();
    }
}
