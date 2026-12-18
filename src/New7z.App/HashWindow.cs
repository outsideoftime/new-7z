using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using New7z.Core;
using Windows.ApplicationModel.DataTransfer;
using static New7z.Core.Loc;

namespace New7z.App;

internal sealed class HashWindow:Window
{
    private readonly string[] paths;
    private readonly string action;
    private readonly CancellationTokenSource cancellation=new();
    private readonly TextBlock status;
    private readonly TextBox results;
    private readonly Button copy;
    private bool closed;

    public HashWindow(string[] paths,string action)
    {
        this.paths=paths;this.action=action;
        var root=new Grid{Padding=new Thickness(24),RowSpacing=12};
        root.RowDefinitions.Add(new(){Height=GridLength.Auto});
        root.RowDefinitions.Add(new(){Height=GridLength.Auto});
        root.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        root.RowDefinitions.Add(new(){Height=GridLength.Auto});
        var title=action switch{"hash-crc32"=>"CRC-32","hash-sha1"=>"SHA-1","hash-sha256"=>"SHA-256",_=>T("全部","All")};
        root.Children.Add(new TextBlock{Text=T("哈希值","CRC SHA")+" · "+title,FontSize=20,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold});
        status=new TextBlock{Text=T("正在计算…","Calculating…"),TextWrapping=TextWrapping.Wrap};
        Grid.SetRow(status,1);root.Children.Add(status);
        results=new TextBox{IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,FontFamily=new Microsoft.UI.Xaml.Media.FontFamily("Consolas")};
        Grid.SetRow(results,2);root.Children.Add(results);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8,HorizontalAlignment=HorizontalAlignment.Right};
        copy=new Button{Content=T("复制","Copy"),IsEnabled=false};
        copy.Click+=(_,_)=>{var data=new DataPackage();data.SetText(results.Text);Clipboard.SetContent(data);status.Text=T("已复制。","Copied.");};
        var close=new Button{Content=T("关闭","Close")};
        close.Click+=(_,_)=>Close();
        buttons.Children.Add(copy);buttons.Children.Add(close);
        Grid.SetRow(buttons,3);root.Children.Add(buttons);
        Content=root;Title="New7z · "+T("哈希值","CRC SHA");
        WindowAppearance.ApplyIconsOnLoad(this,root);WindowAppearance.ApplyTheme(root);WindowAppearance.ApplyCaptionButtons(AppWindow,root.RequestedTheme);
        AppWindow.Resize(new Windows.Graphics.SizeInt32(640,420));
        if(AppWindow.Presenter is OverlappedPresenter presenter)presenter.IsMaximizable=false;
        Closed+=(_,_)=>{closed=true;cancellation.Cancel();cancellation.Dispose();};
        root.Loaded+=async(_,_)=>await RunAsync();
    }

    private async Task RunAsync()
    {
        var algorithms=action switch{"hash-crc32"=>new[]{"crc32"},"hash-sha1"=>new[]{"sha1"},"hash-sha256"=>new[]{"sha256"},_=>new[]{"crc32","sha1","sha256"}};
        var lines=new List<string>();
        try
        {
            for(var i=0;i<paths.Length;i++)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                var path=paths[i];var name=System.IO.Path.GetFileName(path);
                status.Text=T($"正在计算 {i+1}/{paths.Length}…",$"Calculating {i+1}/{paths.Length}…");
                if(Directory.Exists(path)){lines.Add(name+"  "+T("文件夹已跳过","Folder skipped"));continue;}
                foreach(var algorithm in algorithms)
                {
                    var value=await FileHash.ComputeAsync(path,algorithm,cancellation.Token);
                    lines.Add(name+"  "+algorithm.ToUpperInvariant()+"  "+value);
                }
            }
            if(!closed){results.Text=string.Join(Environment.NewLine,lines);status.Text=T("计算完成。","Calculation complete.");copy.IsEnabled=lines.Count>0;}
        }
        catch(OperationCanceledException){}
        catch(Exception ex){if(!closed){status.Text=ex.Message;results.Text=string.Join(Environment.NewLine,lines);}}
    }
}
