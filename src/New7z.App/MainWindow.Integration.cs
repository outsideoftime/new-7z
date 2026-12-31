using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using New7z.Core;
using static New7z.Core.Loc;
namespace New7z.App;

public sealed partial class MainWindow
{
    private async Task RunIntegrationAsync(string action)
    {
        var runtime=AppContext.BaseDirectory.TrimEnd('\\');
        var folder=new DirectoryInfo(runtime);
        var root=folder.Parent?.Name=="Versions"?folder.Parent.Parent!.FullName:runtime;
        var script=System.IO.Path.Combine(runtime,"Installer","Integrate-Shell.ps1");
        if(!File.Exists(script))throw new IOException(T("菜单和关联修复组件缺失，请重新安装 New7z。","The menu and association repair component is missing. Reinstall New7z."));
        var executable=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"WindowsPowerShell","v1.0","powershell.exe");
        var info=new ProcessStartInfo(executable){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden};
        foreach(var value in new[]{"-NoProfile","-NonInteractive","-ExecutionPolicy","Bypass","-File",script,"-Action",action,"-InstallRoot",root,"-RuntimeDirectory",runtime})info.ArgumentList.Add(value);
        using var process=Process.Start(info)??throw new IOException(T("无法启动系统集成组件。","Cannot start the system integration component."));
        await process.WaitForExitAsync();
        if(process.ExitCode!=0)throw new IOException(T("注册未完成。请查看安装目录中的 integration-error.txt。","Registration did not complete. See integration-error.txt in the install folder."));
        // Registration restores bundled icons; reapply the user's theme/overrides immediately.
        await SyncExplorerIconsAsync();
    }
    private void ShowPendingIntegrationError()
    {
        if(AppEnvironment.IsPackaged)return;
        var folder=new DirectoryInfo(AppContext.BaseDirectory.TrimEnd('\\'));
        var root=folder.Parent?.Name=="Versions"?folder.Parent.Parent!.FullName:folder.FullName;
        if(!File.Exists(System.IO.Path.Combine(root,"integration-error.txt")))return;
        Notify(T("右键菜单注册未完成，可在设置 → 资源管理器右键菜单中点击「修复右键菜单注册」。","Context menu registration did not complete. Repair it in Settings → Explorer context menu."),InfoBarSeverity.Warning);
    }
    private void AddPackagedAssociationSettings(StackPanel panel)
    {
        var card=Stack(14);
        card.Children.Add(Text(T("文件关联","File associations"),18,true));
        card.Children.Add(Text(T("Microsoft Store 版本在安装包里声明了 7-Zip 官方支持的解包格式关联，它们会自动出现在「打开方式」列表中。","The Microsoft Store build declares associations for the official 7-Zip extraction formats, so they appear in the \"Open with\" list automatically."),12));
        card.Children.Add(Button(T("选择默认应用","Choose default apps"),(_,_)=>
        {
            try{Process.Start(new ProcessStartInfo("ms-settings:defaultapps"){UseShellExecute=true});}
            catch(Exception ex){Notify(T("无法打开 Windows 设置：","Cannot open Windows Settings: ")+ex.Message,InfoBarSeverity.Error);}
        },true));
        card.Children.Add(Text(T("默认程序由你在 Windows 设置中确认，不会强制替换现有选择。","You confirm default apps in Windows Settings; New7z never forces a replacement."),12));
        panel.Children.Add(Card(card));
        AddDoubleClickSettings(panel);
    }
    private void AddAssociationSettings(StackPanel panel)
    {
        var card=Stack(14);card.Children.Add(Text(T("文件关联","File associations"),18,true));
        card.Children.Add(Text(T("支持 7-Zip 官方列出的全部解包格式及 Zstandard、LZ4 单文件流。注册后可在 Windows「默认应用」中选择 New7z。","Supports all extraction formats listed by 7-Zip, plus Zstandard and LZ4 single-file streams. After registering, choose New7z in Windows Default apps."),12));
        var feedback=new InfoBar{IsOpen=false,IsClosable=false};
        var register=Button(T("注册 / 修复文件关联","Register / repair associations"),(_,_)=>{});
        register.Click+=async(_,_)=>
        {
            register.IsEnabled=false;feedback.IsOpen=false;
            try{await RunIntegrationAsync("Associate");feedback.Severity=InfoBarSeverity.Success;feedback.Title=T("已加入默认应用列表","Added to the Default apps list");feedback.Message=T("点击「选择默认应用」，在 Windows 中选择要由 New7z 打开的格式。","Click \"Choose default apps\" and pick the formats New7z should open in Windows.");}
            catch(Exception ex){feedback.Severity=InfoBarSeverity.Error;feedback.Title=T("文件关联未完成","File associations were not registered");feedback.Message=ex.Message;}
            finally{register.IsEnabled=true;feedback.IsOpen=true;}
        };
        card.Children.Add(register);
        card.Children.Add(Button(T("选择默认应用","Choose default apps"),(_,_)=>
        {
            try{Process.Start(new ProcessStartInfo("ms-settings:defaultapps?registeredAppUser="+Uri.EscapeDataString("New7z")){UseShellExecute=true});}
            catch(Exception ex){feedback.Severity=InfoBarSeverity.Error;feedback.Title=T("无法打开 Windows 设置","Cannot open Windows Settings");feedback.Message=ex.Message;feedback.IsOpen=true;}
        },true));
        card.Children.Add(Text(T("默认程序由你在 Windows 设置中确认，不会强制替换现有选择。","You confirm default apps in Windows Settings; New7z never forces a replacement."),12));
        card.Children.Add(feedback);panel.Children.Add(Card(card));
        AddDoubleClickSettings(panel);
    }
    private void AddDoubleClickSettings(StackPanel panel)
    {
        var actions=new[]{"open","smart-extract"};
        var choice=new ComboBox{Header=T("双击压缩包","Double-click an archive"),ItemsSource=new[]{T("打开压缩包","Open the archive"),T("智能解压","Smart Extract")},SelectedIndex=Math.Max(0,Array.IndexOf(actions,UserSettings.NormalizeDoubleClick(settings.DoubleClickAction))),HorizontalAlignment=HorizontalAlignment.Stretch};
        choice.SelectionChanged+=(_,_)=>
        {
            var value=actions[choice.SelectedIndex];
            if(value==settings.DoubleClickAction)return;
            settings.DoubleClickAction=value;settings.Save();
        };
        var section=Stack(12);section.Children.Add(choice);
        section.Children.Add(Text(T("此设置用于指定在资源管理器中双击已关联压缩包时的操作。","Choose what happens when you double-click an associated archive in Explorer."),12));
        panel.Children.Add(Card(section));

        ArchiveEntryOpenMode[] entryModes=[ArchiveEntryOpenMode.Preview,ArchiveEntryOpenMode.SystemApp,ArchiveEntryOpenMode.PreviewOrSystemApp];
        var entryChoice=new ComboBox
        {
            Header=T("双击包内文件","Double-click a file inside an archive"),
            ItemsSource=new[]{
                T("压缩包内预览","Preview in New7z"),
                T("使用系统应用打开","Open with the Windows default app"),
                T("不支持预览时尝试用系统应用打开","Try the Windows default app for files that cannot be previewed")
            },
            SelectedIndex=Array.IndexOf(entryModes,settings.GetArchiveEntryDoubleClickMode()),
            HorizontalAlignment=HorizontalAlignment.Stretch
        };
        entryChoice.SelectionChanged+=(_,_)=>
        {
            var index=entryChoice.SelectedIndex;
            if(index<0)return;
            var next=entryModes[index];
            if(next==settings.GetArchiveEntryDoubleClickMode())return;
            var previous=settings.ArchiveEntryDoubleClickMode;
            try{settings.ArchiveEntryDoubleClickMode=next;settings.Save();}
            catch(Exception ex)
            {
                settings.ArchiveEntryDoubleClickMode=previous;
                entryChoice.SelectedIndex=Array.IndexOf(entryModes,settings.GetArchiveEntryDoubleClickMode());
                Notify(ex.Message,InfoBarSeverity.Error);
            }
        };
        panel.Children.Add(Card(entryChoice));
    }
}
