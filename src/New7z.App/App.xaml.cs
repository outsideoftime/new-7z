using Microsoft.UI.Xaml;
using New7z.Core;
namespace New7z.App;
public partial class App:Application
{
    public static MainWindow? Window { get; private set; }
    private Microsoft.UI.Xaml.Window? taskWindow;
    public App(){InitializeComponent();UnhandledException+=(_,e)=>LogError(e.Exception);}
    private static void LogError(Exception error)
    {
        try
        {
            var folder=UserSettings.Folder;Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder,"error.log"),DateTimeOffset.Now.ToString("o")+" "+error+Environment.NewLine);
        }
        catch{}
    }
    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        var settings=UserSettings.Load();Loc.Language=Loc.Resolve(settings.Language);
        try{new ExplorerPreferencesStore(!AppEnvironment.IsStoreBuild).Initialize();}
        catch(Exception ex){LogError(ex);}
        var command=Environment.GetCommandLineArgs().Skip(1).ToArray();
        if(command.Length==2&&command[0]=="--shell-request")
        {
            try
            {
                var request=await ShellRequest.ReadAsync(command[1]);
                if(request.Action=="open"){Window=new MainWindow(request.Paths[0],settings);Window.Activate();}
                else if(request.Action.StartsWith("hash-")){taskWindow=new HashWindow(request.Paths,request.Action);taskWindow.Activate();}
                else {taskWindow=new ShellTaskWindow(request);taskWindow.Activate();}
            }
            catch(Exception ex){taskWindow=new ShellTaskWindow(null,ex.Message);taskWindow.Activate();}
            return;
        }
        if(UserSettings.SmartExtractLaunch(command,settings.DoubleClickAction,File.Exists) is {Length:>0} archives)
        {
            taskWindow=new ShellTaskWindow(new ShellRequest("extract-named",archives));taskWindow.Activate();return;
        }
        Window=new MainWindow(startupSettings:settings);Window.Activate();
    }
}
