using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using New7z.Core;
using Windows.ApplicationModel.DataTransfer;
using static New7z.Core.Loc;

namespace New7z.App;

public sealed partial class MainWindow
{
    private async Task BatchCompressDialogAsync()
    {
        if(dialogGate.CurrentCount==0)return;

        var acceptingSources=true;
        var suggestedDestination="";
        var panel=Stack(12);
        var sources=new ListView{Height=124,SelectionMode=ListViewSelectionMode.Multiple};
        AutomationProperties.SetName(sources,T("压缩来源","Compression sources"));
        var sourcePaths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var selectionText=Text("",12);
        var sourcePanel=Stack(6);
        sourcePanel.Children.Add(selectionText);
        sourcePanel.Children.Add(sources);
        var dropArea=Card(sourcePanel);
        dropArea.Padding=new Thickness(12);
        dropArea.AllowDrop=true;
        panel.Children.Add(dropArea);

        var buttons=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};
        panel.Children.Add(buttons);
        var destination=Input(T("保存到","Save to"));
        panel.Children.Add(destination);
        panel.Children.Add(Button(T("选择保存文件夹","Choose output folder"),async(_,_)=>
        {
            try
            {
                var folder=await PickFolderAsync();
                if(acceptingSources&&folder!=null)destination.Text=folder;
            }
            catch(Exception ex){Notify(ex.Message,InfoBarSeverity.Error);}
        }));

        var formats=new[]{"7z","zip","tar"};
        var format=new ComboBox{Header=T("格式","Format"),ItemsSource=formats,SelectedIndex=Math.Max(0,Array.IndexOf(formats,UserSettings.NormalizeFormat(settings.DefaultFormat))),HorizontalAlignment=HorizontalAlignment.Stretch};
        var level=new ComboBox{Header=T("压缩级别","Compression level"),ItemsSource=new[]{T("标准","Normal"),T("更快","Faster"),T("更小","Smaller")},SelectedIndex=0,HorizontalAlignment=HorizontalAlignment.Stretch};
        level.IsEnabled=format.SelectedIndex!=2;
        format.SelectionChanged+=(_,_)=>level.IsEnabled=format.SelectedIndex!=2;
        panel.Children.Add(format);
        panel.Children.Add(level);
        var error=Text("",12);
        error.Foreground=new SolidColorBrush(Microsoft.UI.Colors.Firebrick);
        panel.Children.Add(error);
        var form=new UserControl{Content=panel};
        var dialog=Dialog(T("批量压缩","Batch compress"),new ScrollViewer{Content=form,MaxHeight=560,MinWidth=480},T("开始压缩","Start compression"));

        void AddSources(IEnumerable<string> paths)
        {
            if(!acceptingSources)return;
            foreach(var path in paths.Where(path=>!string.IsNullOrWhiteSpace(path)))
            {
                var full=Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
                if(sourcePaths.Add(full))sources.Items.Add(full);
            }
            error.Text="";
            RefreshSources();
        }

        buttons.Children.Add(Button(T("添加文件","Add files"),async(_,_)=>
        {
            try{AddSources(await PickFilesAsync());}
            catch(Exception ex){error.Text=ex.Message;}
        }));
        buttons.Children.Add(Button(T("添加文件夹","Add folders"),(_,_)=>
        {
            try{AddSources(PickCompressionFolders());}
            catch(Exception ex){error.Text=ex.Message;}
        }));
        var remove=Button(T("移除选中项","Remove selected"),(_,_)=>
        {
            var selected=sources.SelectedItems.Cast<string>().ToArray();
            foreach(var path in selected)
            {
                sourcePaths.Remove(path);
                sources.Items.Remove(path);
            }
            error.Text="";
            RefreshSources();
        });
        remove.IsEnabled=false;
        sources.SelectionChanged+=(_,_)=>remove.IsEnabled=sources.SelectedItems.Count>0;
        buttons.Children.Add(remove);

        void RefreshSources()
        {
            var count=sources.Items.Count;
            selectionText.Text=count==0
                ?T("将文件或文件夹拖到这里","Drop files or folders here")
                :T($"已添加 {count} 项，每项生成一个压缩包",$"{count} items added, one archive per item");
            var next=count>0?ShellPaths.SuggestedFolder([(string)sources.Items[0]]):"";
            if(destination.Text==suggestedDestination)destination.Text=next;
            suggestedDestination=next;
            dialog.IsPrimaryButtonEnabled=count>0;
        }

        dropArea.DragOver+=(_,e)=>
        {
            e.Handled=true;
            e.AcceptedOperation=acceptingSources&&e.DataView.Contains(StandardDataFormats.StorageItems)?DataPackageOperation.Copy:DataPackageOperation.None;
        };
        dropArea.Drop+=async(_,e)=>
        {
            e.Handled=true;
            if(!acceptingSources||!e.DataView.Contains(StandardDataFormats.StorageItems))return;
            var deferral=e.GetDeferral();
            try
            {
                var items=await e.DataView.GetStorageItemsAsync();
                if(acceptingSources)AddSources(items.Select(item=>item.Path));
            }
            catch(Exception ex){if(acceptingSources)error.Text=ex.Message;}
            finally{deferral.Complete();}
        };

        RefreshSources();
        (string Source,string Target)[] plan=[];
        var archiveFormat="7z";
        var compressionLevel=5;
        dialog.PrimaryButtonClick+=async(_,e)=>
        {
            var deferral=e.GetDeferral();
            acceptingSources=false;
            form.IsEnabled=false;
            dialog.IsPrimaryButtonEnabled=false;
            error.Text="";
            try
            {
                var folder=destination.Text.Trim();
                if(!Path.IsPathFullyQualified(folder))throw new ArgumentException(T("请选择保存文件夹，或输入完整路径。","Choose an output folder or enter its full path."));
                var root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
                var inputs=sources.Items.Cast<string>().ToArray();
                archiveFormat=format.SelectedItem as string??"7z";
                compressionLevel=level.SelectedIndex switch{1=>1,2=>9,_=>5};
                var reserved=jobs.Where(job=>job.Active).Select(job=>job.Destination).ToHashSet(StringComparer.OrdinalIgnoreCase);
                plan=await Task.Run(()=>PlanBatchCompression(inputs,root,archiveFormat,reserved));
            }
            catch(Exception ex)
            {
                e.Cancel=true;
                error.Text=ex.Message;
            }
            finally
            {
                acceptingSources=true;
                form.IsEnabled=true;
                dialog.IsPrimaryButtonEnabled=sources.Items.Count>0;
                deferral.Complete();
            }
        };

        var submitted=await ShowDialogAsync(dialog)==ContentDialogResult.Primary;
        acceptingSources=false;
        if(submitted)QueueBatchCompression(plan,archiveFormat,compressionLevel);
    }

    private static (string Source,string Target)[] PlanBatchCompression(string[] sources,string root,string format,HashSet<string> reserved)
    {
        if(File.Exists(root))throw new IOException(T("保存路径指向文件，请选择一个文件夹。","The output path is a file. Choose a folder."));
        foreach(var folder in sources.Where(Directory.Exists))
        {
            var prefix=Path.EndsInDirectorySeparator(folder)?folder:folder+Path.DirectorySeparatorChar;
            if(string.Equals(root,folder,StringComparison.OrdinalIgnoreCase)||root.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))
                throw new IOException(T("请选择来源文件夹以外的保存位置。","Choose an output folder outside the source folders."));
        }
        reserved.UnionWith(sources);
        return sources.Select(source=>(source,ShellPaths.UniqueOutput(Path.Combine(root,ShellPaths.SuggestedFileName([source],format)),reserved))).ToArray();
    }

    private void QueueBatchCompression((string Source,string Target)[] plan,string format,int level)
    {
        var method=CompressionOptions.Default(settings,format);
        var results=plan.Select(item=>new BatchResult(item.Source+" → "+Path.GetFileName(item.Target))).ToArray();
        lastBatchResults=results;
        var queued=false;
        for(var i=0;i<plan.Length;i++)
        {
            var (source,target)=plan[i];
            var result=results[i];
            var accepted=QueueJob(T("批量压缩 ","Batch compress ")+Path.GetFileName(target),target,async(progress,cancellation)=>
            {
                result.State=1;
                if(ReferenceEquals(lastBatchResults,results))RefreshBatchSummary();
                await engine.CreateAsync(target,[source],format,level,method:method,progress:progress,cancellation:cancellation);
            },false,ended:job=>
            {
                result.State=job.Succeeded?2:job.Cancelled?4:3;
                if(ReferenceEquals(lastBatchResults,results))RefreshBatchSummary();
            });
            if(!accepted)
            {
                for(var pending=i;pending<results.Length;pending++)results[pending].State=4;
                break;
            }
            queued=true;
        }
        if(queued)SelectPage("tasks");
    }

    private string[] PickCompressionFolders()
    {
        var result=NzPickFolders(Hwnd,T("选择要压缩的文件夹","Select folders to compress"),out var paths,out var length);
        try
        {
            if(result==unchecked((int)0x800704C7))return []; // The user cancelled the native picker.
            Marshal.ThrowExceptionForHR(result);
            return length==0?[]:Marshal.PtrToStringUni(paths,length).Split('\0',StringSplitOptions.RemoveEmptyEntries);
        }
        finally{Marshal.FreeCoTaskMem(paths);}
    }

    [DllImport("New7z.Native.dll",CallingConvention=CallingConvention.Cdecl,CharSet=CharSet.Unicode,ExactSpelling=true)]
    private static extern int NzPickFolders(nint owner,string title,out nint paths,out int length);
}
