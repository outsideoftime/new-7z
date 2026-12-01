using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using New7z.Core;
using Windows.System;
using static New7z.Core.Loc;

namespace New7z.App;

internal static class ExtractionFeedbackDialog
{
    public static async Task<bool?> ShowAsync(XamlRoot root,ElementTheme theme,string archivePath,string error,int hresult)
    {
        var appVersion=typeof(App).Assembly.GetName().Version?.ToString(3)??"unknown";
        var uri=ExtractionFeedbackIssue.CreateIssueUri(appVersion,Environment.OSVersion.VersionString,RuntimeInformation.ProcessArchitecture.ToString(),Path.GetExtension(archivePath),error,hresult);
        var details=new StackPanel{Spacing=8};
        details.Children.Add(new TextBlock{Text=T("这会打开 New7z 的 GitHub 问题反馈表单。内容不会自动提交；请检查表单后自行决定是否发布。GitHub Issues 对公众可见：请勿填写密码或其他敏感信息。","This opens New7z's GitHub issue form. Nothing is submitted automatically; review the form and decide whether to post it. GitHub issues are public: do not include passwords or other sensitive information."),TextWrapping=TextWrapping.Wrap});
        details.Children.Add(new TextBlock{Text=T("预填内容包括：\n• New7z 版本\n• Windows 版本/内部版本号\n• 进程架构\n• 压缩包格式（扩展名）\n• 解压错误文本和 HRESULT（较长时会截短）\n• 供你补充压缩包生成工具、Bandizip 是否能解压以及复现步骤","The form is prefilled with:\n• New7z version\n• Windows version/build\n• Process architecture\n• Archive format (extension)\n• Extraction error text and HRESULT (long messages may be shortened)\n• Prompts for the archive creator, whether Bandizip can extract it, and reproduction steps"),TextWrapping=TextWrapping.Wrap});
        details.Children.Add(new TextBlock{Text=T("不会附加压缩包、日志、完整压缩包路径或密码。错误文本可能含本机文件/文件夹路径，且问题会公开显示，请打开表单后仔细检查并删除敏感信息。","The form does not attach the archive, logs, full archive path, or password. Error text may contain local file or folder paths, and posted issues are public; review the form and remove sensitive information.") ,TextWrapping=TextWrapping.Wrap});
        var dialog=new ContentDialog
        {
            Title=T("反馈解压失败","Report extraction failure"),
            Content=details,
            PrimaryButtonText=T("打开 GitHub 反馈表单","Open GitHub feedback form"),
            CloseButtonText=T("取消","Cancel"),
            DefaultButton=ContentDialogButton.Close,
            XamlRoot=root,
            RequestedTheme=theme
        };
        if(await dialog.ShowAsync()!=ContentDialogResult.Primary)return null;
        try{return await Launcher.LaunchUriAsync(new Uri(uri));}
        catch{return false;}
    }
}
