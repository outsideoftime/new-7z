using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using New7z.Core;
using static New7z.Core.Loc;
namespace New7z.App;

public sealed partial class MainWindow
{
    private void AddPasswordSettings(StackPanel panel)
    {
        var section=Stack(12);
        section.Children.Add(Text(T("压缩包密码只在成功验证后记住，并按当前 Windows 用户加密保存。密码按压缩包完整路径匹配；重命名或移动压缩包后，需要重新输入一次。","Passwords are remembered after successful validation and encrypted for the current Windows user. They are matched by full archive path; after moving or renaming an archive, enter its password once again."),12));
        section.Children.Add(Text(T("已记住的密码","Remembered passwords"),18,true));
        var feedback=new InfoBar{IsOpen=false,IsClosable=false};section.Children.Add(feedback);
        var entriesPanel=Stack(8);section.Children.Add(entriesPanel);
        void Refresh()
        {
            entriesPanel.Children.Clear();feedback.IsOpen=false;
            IReadOnlyList<SavedArchivePassword> entries;
            try{entries=PasswordStore.ReadAll();}
            catch(Exception ex){feedback.Severity=InfoBarSeverity.Error;feedback.Title=T("无法读取密码库","Could not read the password manager");feedback.Message=ex.Message;feedback.IsOpen=true;return;}
            if(entries.Count==0){entriesPanel.Children.Add(Text(T("还没有保存密码。打开加密压缩包并成功输入密码后，会自动添加到这里。","No passwords are saved yet. Open an encrypted archive and enter its password successfully to add it here."),13));return;}
            foreach(var entry in entries)
            {
                var card=Stack(8);
                card.Children.Add(Text(entry.FileName,15,true));
                var location=Text(entry.ArchivePath,12);location.TextWrapping=TextWrapping.Wrap;location.Opacity=0.72;card.Children.Add(location);
                var value=Text("••••••••",14);value.TextTrimming=TextTrimming.CharacterEllipsis;card.Children.Add(value);
                var actions=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};
                var revealed=false;
                var reveal=Button(T("显示","Show"),(_,_)=>{});
                reveal.Click+= (sender,_)=>{revealed=!revealed;value.Text=revealed?entry.Password:"••••••••";((Button)sender).Content=revealed?T("隐藏","Hide"):T("显示","Show");};
                var remove=Button(T("删除","Delete"),async(_,_)=>
                {
                    var confirm=Dialog(T("删除已保存密码？","Remove saved password?"),Text(T($"将从密码管理中删除「{entry.FileName}」的密码。此操作不会删除压缩包。",$"Remove the saved password for “{entry.FileName}”. The archive will not be changed.")),T("删除密码","Remove password"));
                    confirm.DefaultButton=ContentDialogButton.Close;
                    if(await ShowDialogAsync(confirm)!=ContentDialogResult.Primary)return;
                    try{PasswordStore.Forget(entry.ArchivePath);Refresh();feedback.Severity=InfoBarSeverity.Success;feedback.Title=T("密码已删除","Password removed");feedback.Message=entry.FileName;feedback.IsOpen=true;}
                    catch(Exception ex){feedback.Severity=InfoBarSeverity.Error;feedback.Title=T("无法删除密码","Could not remove the password");feedback.Message=ex.Message;feedback.IsOpen=true;}
                });
                actions.Children.Add(reveal);actions.Children.Add(remove);card.Children.Add(actions);
                entriesPanel.Children.Add(Card(card));
            }
        }
        Refresh();panel.Children.Add(Card(section));
    }

    private void AddExtractionSettings(StackPanel panel)
    {
        var section=Stack(12);
        section.Children.Add(Text(T("解压","Extraction"),18,true));
        var recycle=new ToggleSwitch
        {
            Header=T("完整解压后将原压缩包移到回收站","Move source archive to the Recycle Bin after complete extraction"),
            IsOn=settings.RecycleArchiveAfterExtraction,OnContent=T("开启","On"),OffContent=T("关闭","Off")
        };
        recycle.Toggled+=(_,_)=>
        {
            var previous=settings.RecycleArchiveAfterExtraction;
            if(previous==recycle.IsOn)return;
            settings.RecycleArchiveAfterExtraction=recycle.IsOn;
            try{settings.Save();}
            catch(Exception ex)
            {
                settings.RecycleArchiveAfterExtraction=previous;
                recycle.IsOn=previous;
                Notify(ex.Message,InfoBarSeverity.Error);
            }
        };
        section.Children.Add(recycle);
        section.Children.Add(Text(T(
            "适用于全部解压、批量解压和资源管理器中的整包解压。解压失败、取消、密码错误、跳过条目或解压分卷时保留原包。",
            "Applies to Extract all, batch extraction, and full extraction from Explorer. The source stays if extraction fails, is cancelled, encounters an incorrect password, skips any entries, or uses a split archive."),12));
        panel.Children.Add(Card(section));
    }

    private void AddCompressionSettings(StackPanel panel)
    {
        var formats=new[]{"7z","zip","tar","zst","lz4"};
        var section=Stack(12);
        section.Children.Add(Text(T("默认压缩格式","Default archive format"),18,true));
        var choice=new ComboBox{Header=T("新建压缩包时默认使用","Default for new archives"),ItemsSource=new[]{T("7z（LZMA2，压缩率最高）","7z (LZMA2, smallest)"),T("ZIP（兼容性最好）","ZIP (most compatible)"),T("TAR（不压缩，仅打包）","TAR (uncompressed archive)"),T("Zstandard（单文件）","Zstandard (single file)"),T("LZ4（单文件）","LZ4 (single file)")},SelectedIndex=Math.Max(0,Array.IndexOf(formats,UserSettings.NormalizeFormat(settings.DefaultFormat))),HorizontalAlignment=HorizontalAlignment.Stretch};
        choice.SelectionChanged+=(_,_)=>
        {
            var value=formats[choice.SelectedIndex];
            if(value==settings.DefaultFormat)return;
            settings.DefaultFormat=value;settings.Save();
        };
        section.Children.Add(choice);
        section.Children.Add(Text(T("用于主界面「新建压缩」和右键「新建压缩包…」的默认格式。快捷命令「压缩为 7Z / ZIP / TAR」始终按所选命令执行。","Used by New archive in the app and New archive… in Explorer. The Compress to 7Z / ZIP / TAR shortcuts always follow the chosen command."),12));
        section.Children.Add(Text(T("默认压缩方法","Default compression method"),18,true));
        section.Children.Add(MethodChoice("7z",settings.Default7zMethod,value=>{settings.Default7zMethod=value;settings.Save();}));
        section.Children.Add(MethodChoice("zip",settings.DefaultZipMethod,value=>{settings.DefaultZipMethod=value;settings.Save();}));
        section.Children.Add(Text(T("7z 和 ZIP 可分别选择新建时使用的方法；TAR 仅打包，不使用压缩方法。存储（不压缩）速度最快但体积最大；部分 ZIP 方法可能不被其他解压软件支持。","7z and ZIP can use different default methods. TAR only packs files and does not use a compression method. Store is fastest but largest; some ZIP methods may not open in other archivers."),12));
        panel.Children.Add(Card(section));
    }
    private static ComboBox MethodChoice(string format,string current,Action<string> save)
    {
        var choices=CompressionOptions.For(format);
        var normalized=CompressionMethods.Normalize(format,current)??CompressionMethods.Default(format);
        var combo=new ComboBox{Header=format=="7z"?T("7z 压缩方法","7z compression method"):T("ZIP 压缩方法","ZIP compression method"),ItemsSource=choices,SelectedIndex=Math.Max(0,choices.ToList().FindIndex(item=>item.Value==normalized)),HorizontalAlignment=HorizontalAlignment.Stretch};
        combo.SelectionChanged+=(_,_)=>{if(combo.SelectedItem is CompressionChoice value)save(value.Value);};
        return combo;
    }
    private void AddExplorerSettings(StackPanel panel)
    {
        var store=new ExplorerPreferencesStore(!AppEnvironment.IsStoreBuild);ExplorerPreferences saved;
        try{saved=store.Read();}
        catch(Exception ex){panel.Children.Add(Card(Text(T("无法读取右键菜单设置：","Cannot read the Explorer menu settings: ")+ex.Message)));return;}
        var section=Stack(14);section.Children.Add(Text(T("资源管理器右键菜单","Explorer context menu"),18,true));
        var enabled=new ToggleSwitch{Header=T("显示 New7z 右键菜单","Show the New7z context menu"),IsOn=saved.MenuEnabled,OnContent=T("显示","Show"),OffContent=T("不显示","Hidden")};section.Children.Add(enabled);
        section.Children.Add(Text(T("选择命令后点击「应用菜单设置」。菜单会根据文件类型自动筛选。","Choose commands, then click Apply. Commands are filtered by file type."),12));
        section.Children.Add(Text(T("Windows 10 兼容菜单会将命令直接放在右键菜单一级；Windows 11 现代菜单保留 New7z 入口。","The Windows 10 compatibility menu puts commands directly at the top level; Windows 11 keeps the modern New7z entry."),12));
        var commands=Stack(6);section.Children.Add(commands);
        var choices=new List<(ExplorerCommands Flag,CheckBox Box)>();
        foreach(var (flag,label) in new[]{
            (ExplorerCommands.Open,T("用 New7z 打开","Open with New7z")),(ExplorerCommands.ExtractNamed,T("智能解压","Smart Extract")),
            (ExplorerCommands.ExtractTo,T("解压到…","Extract to…")),(ExplorerCommands.ExtractHere,T("解压到当前文件夹","Extract here")),(ExplorerCommands.Test,T("测试完整性","Test archive")),
            (ExplorerCommands.Create,T("新建压缩包…","New archive…")),(ExplorerCommands.Create7z,T("压缩为 7Z","Compress to 7Z")),(ExplorerCommands.CreateZip,T("压缩为 ZIP","Compress to ZIP")),(ExplorerCommands.CreateTar,T("压缩为 TAR","Compress to TAR"))})
        {
            var box=new CheckBox{Content=label,IsChecked=saved.Commands.HasFlag(flag)};commands.Children.Add(box);choices.Add((flag,box));
        }
        var editableCommands=choices.Aggregate(ExplorerCommands.None,(value,item)=>value|item.Flag);
        var save=Button(T("应用菜单设置","Apply menu settings"),(_,_)=>{} ,true);section.Children.Add(save);
        var repair=Button(T("修复右键菜单注册","Repair menu registration"),(_,_)=>{});if(!AppEnvironment.IsPackaged)section.Children.Add(repair);
        var feedback=new InfoBar{IsOpen=false,IsClosable=false};section.Children.Add(feedback);
        var popup=Stack(14);popup.Children.Add(Text(T("任务弹出窗口","Task popup window"),18,true));
        var closeMode=new ComboBox{Header=T("任务成功后","After a successful task"),ItemsSource=new[]{T("手动关闭（默认）","Close manually (default)"),T("自动关闭","Close automatically")},SelectedIndex=saved.AutoCloseOnSuccess?1:0,HorizontalAlignment=HorizontalAlignment.Stretch};popup.Children.Add(closeMode);
        popup.Children.Add(Text(T("自动关闭仅用于成功完成的任务。失败或取消时保留窗口，便于查看原因。","Automatic close only applies to successful tasks. Failed or cancelled tasks keep the window so you can see why."),12));
        var popupFeedback=new InfoBar{IsOpen=false,IsClosable=false};popup.Children.Add(popupFeedback);
        bool applying=false;
        repair.Click+=async(_,_)=>
        {
            repair.IsEnabled=false;feedback.IsOpen=false;
            try{await RunIntegrationAsync("Repair");feedback.Severity=InfoBarSeverity.Success;feedback.Title=T("右键菜单注册已修复","Context menu registration repaired");feedback.Message=T("Windows 10 兼容模式会将命令放在一级菜单；Windows 11 现代模式继续使用 New7z 菜单。已通知资源管理器刷新。","Windows 10 compatibility mode places commands at the top level; Windows 11 modern mode keeps the New7z menu. Explorer has been asked to refresh.");}
            catch(Exception ex){feedback.Severity=InfoBarSeverity.Error;feedback.Title=T("无法修复菜单","Cannot repair the menu");feedback.Message=ex.Message;}
            finally{repair.IsEnabled=true;feedback.IsOpen=true;}
        };
        void UpdateDirty()
        {
            foreach(var item in choices)item.Box.IsEnabled=enabled.IsOn;
            var mask=choices.Aggregate(ExplorerCommands.None,(value,item)=>item.Box.IsChecked==true?value|item.Flag:value);
            save.IsEnabled=!applying&&(enabled.IsOn!=saved.MenuEnabled||mask!=(saved.Commands&editableCommands));
        }
        enabled.Toggled+=(_,_)=>UpdateDirty();foreach(var item in choices){item.Box.Checked+=(_,_)=>UpdateDirty();item.Box.Unchecked+=(_,_)=>UpdateDirty();}
        save.Click+=(_,_)=>
        {
            if(applying)return;applying=true;save.IsEnabled=false;feedback.IsOpen=false;
            try
            {
                var mask=choices.Aggregate(ExplorerCommands.None,(value,item)=>item.Box.IsChecked==true?value|item.Flag:value);
                if(enabled.IsOn&&mask==ExplorerCommands.None)throw new IOException(T("请至少勾选一个命令，或关闭 New7z 右键菜单。","Select at least one command, or turn the New7z menu off."));
                // Preserve a popup policy that may have been changed in another window.
                saved=store.Update(current=>current with{MenuEnabled=enabled.IsOn,Commands=(current.Commands&~editableCommands)|mask});
                feedback.Severity=InfoBarSeverity.Success;feedback.Title=T("菜单设置已保存","Menu settings saved");feedback.Message=T("下次打开右键菜单时生效，部分窗口可能需要重新打开。","Takes effect the next time the menu opens; some windows may need to be reopened.");
            }
            catch(Exception ex){feedback.Severity=InfoBarSeverity.Error;feedback.Title=T("未能应用菜单设置","Could not apply the menu settings");feedback.Message=ex.Message;}
            finally{applying=false;feedback.IsOpen=true;UpdateDirty();}
        };
        bool restoring=false;
        closeMode.SelectionChanged+=(_,_)=>
        {
            if(restoring)return;
            try
            {
                var current=store.Update(previous=>previous with{AutoCloseOnSuccess=closeMode.SelectedIndex==1});saved=saved with{AutoCloseOnSuccess=current.AutoCloseOnSuccess};
                popupFeedback.Severity=InfoBarSeverity.Success;popupFeedback.Title=T("关闭方式已保存","Close behavior saved");popupFeedback.Message=current.AutoCloseOnSuccess?T("成功后自动关闭；失败和取消时保留。","Closes after success; failed and cancelled tasks stay open."):T("任务结束后保留窗口，由你手动关闭。","The window stays open after a task so you can close it yourself.");
            }
            catch(Exception ex)
            {
                restoring=true;closeMode.SelectedIndex=saved.AutoCloseOnSuccess?1:0;restoring=false;
                popupFeedback.Severity=InfoBarSeverity.Error;popupFeedback.Title=T("未能保存关闭方式","Could not save the close behavior");popupFeedback.Message=ex.Message;
            }
            popupFeedback.IsOpen=true;
        };
        UpdateDirty();panel.Children.Add(Card(section));panel.Children.Add(Card(popup));
        if(!AppEnvironment.IsPackaged)
        {
        var system=Stack(14);system.Children.Add(Text(T("Windows 自带压缩菜单","Windows built-in compress menu"),18,true));
        var systemStore=new WindowsCompressMenuSettingsStore();
        var hideSystemMenu=new ToggleSwitch{Header=T("隐藏 Windows「压缩到」菜单","Hide the Windows \"Compress to\" menu"),IsOn=saved.HideWindowsCompressMenu,OnContent=T("隐藏","Hidden"),OffContent=T("显示","Visible")};system.Children.Add(hideSystemMenu);
        var systemMenuSupported=OperatingSystem.IsWindowsVersionAtLeast(10,0,26100);
        hideSystemMenu.IsEnabled=systemMenuSupported;
        system.Children.Add(Text(systemMenuSupported
            ?T("适用于 Windows 11 24H2 及更新版本，仅影响当前用户。保存后会通知资源管理器刷新；如菜单仍显示，请重新启动资源管理器。","For Windows 11 24H2 and later; affects the current user only. Explorer is asked to refresh; restart Explorer if the menu still appears.")
            :T("此选项需要 Windows 11 24H2 或更新版本。","This option requires Windows 11 24H2 or later."),12));
        var systemFeedback=new InfoBar{IsOpen=false,IsClosable=false};system.Children.Add(systemFeedback);
        bool changingSystemMenu=false,restoringSystemMenu=false;
        hideSystemMenu.Toggled+=(_,_)=>
        {
            if(restoringSystemMenu||changingSystemMenu)return;
            changingSystemMenu=true;hideSystemMenu.IsEnabled=false;systemFeedback.IsOpen=false;
            try
            {
                var restored=systemStore.SetHidden(hideSystemMenu.IsOn);saved=saved with{HideWindowsCompressMenu=hideSystemMenu.IsOn};
                if(restored)
                {
                    systemFeedback.Severity=InfoBarSeverity.Success;systemFeedback.Title=hideSystemMenu.IsOn?T("Windows 压缩菜单已隐藏","The Windows compress menu is hidden"):T("New7z 已恢复修改前的 Windows 菜单设置","New7z restored the previous Windows menu setting");
                    systemFeedback.Message=T("已通知资源管理器刷新。重新打开右键菜单；如仍未更新，请重新启动资源管理器。","Explorer has been asked to refresh. Reopen the menu; restart Explorer if it still looks the same.");
                }
                else
                {
                    systemFeedback.Severity=InfoBarSeverity.Warning;systemFeedback.Title=T("已保留其他程序的设置","Another program's setting was kept");
                    systemFeedback.Message=T("检测到 Windows 菜单设置已被其他程序修改，New7z 保留了该值；菜单最终显示状态可能受其他设置影响。","The Windows menu setting was changed by another program, so New7z kept it; the final menu state may depend on other settings.");
                }
            }
            catch(Exception ex)
            {
                restoringSystemMenu=true;hideSystemMenu.IsOn=saved.HideWindowsCompressMenu;restoringSystemMenu=false;
                systemFeedback.Severity=InfoBarSeverity.Error;systemFeedback.Title=T("未能更新 Windows 压缩菜单设置","Could not update the Windows compress menu setting");systemFeedback.Message=ex.Message;
            }
            finally{changingSystemMenu=false;hideSystemMenu.IsEnabled=true;systemFeedback.IsOpen=true;}
        };
        panel.Children.Add(Card(system));
        }
    }
    private void AddRecentSettings(StackPanel panel)
    {
        var section=Stack(12);section.Children.Add(Text(T("最近使用","Recent"),18,true));
        var showRecent=new ToggleSwitch{Header=T("显示最近使用","Show Recent"),IsOn=settings.ShowRecent,OnContent=T("显示","Show"),OffContent=T("隐藏","Hidden")};section.Children.Add(showRecent);
        section.Children.Add(Text(T("关闭后主页不再显示最近使用，也不记录新打开的压缩包；已有记录保留，重新打开后恢复显示。","When off, Home hides Recent and new archives are not recorded. Existing entries are kept and shown again when this is turned back on."),12));
        var feedback=new InfoBar{IsOpen=false,IsClosable=false};section.Children.Add(feedback);
        showRecent.Toggled+=(_,_)=>
        {
            if(settings.ShowRecent==showRecent.IsOn)return;
            settings.ShowRecent=showRecent.IsOn;settings.Save();
            feedback.Severity=InfoBarSeverity.Success;feedback.Title=T("最近使用设置已保存","Recent setting saved");
            feedback.Message=settings.ShowRecent?T("主页会显示最近使用，并记录新打开的压缩包。","Home shows Recent and records newly opened archives."):T("主页不再显示最近使用，也不再记录新打开的压缩包。","Home hides Recent and no longer records newly opened archives.");
            feedback.IsOpen=true;
        };
        panel.Children.Add(Card(section));
    }
}
