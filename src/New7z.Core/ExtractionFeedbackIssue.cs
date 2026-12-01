using System.Text;

namespace New7z.Core;

public static class ExtractionFeedbackIssue
{
    public const string IssuesUrl="https://github.com/outsideoftime/new-7z/issues/new";
    private const int MaxErrorLength=512;
    private const int MaxIssueUriLength=6000;

    public static string CreateIssueUri(string appVersion,string windowsVersion,string architecture,string archiveExtension,string error,int hresult)
    {
        var extension=new string((archiveExtension??"").Where(c=>char.IsLetterOrDigit(c)||c=='.').Take(24).ToArray()).Trim('.').ToLowerInvariant();
        if(extension.Length==0)extension="unknown";
        var message=(error??"").Replace("\0","");
        if(message.Length>MaxErrorLength)message=message[..MaxErrorLength]+"…";

        string uri;
        do
        {
            var body=new StringBuilder()
                .AppendLine("## 解压失败反馈")
                .Append("- New7z 版本：").AppendLine(Short(appVersion))
                .Append("- Windows 版本/内部版本号：").AppendLine(Short(windowsVersion))
                .Append("- 进程架构：").AppendLine(Short(architecture))
                .Append("- 压缩包格式：.").AppendLine(extension)
                .Append("- HRESULT：0x").AppendLine(unchecked((uint)hresult).ToString("X8"))
                .AppendLine()
                .AppendLine("### 解压错误文本（请检查并移除本地路径等个人信息）")
                .AppendLine("```")
                .AppendLine(message)
                .AppendLine("```")
                .AppendLine()
                .AppendLine("### 请补充")
                .AppendLine("- 压缩包由什么软件或设备生成？")
                .AppendLine("- Bandizip 是否可以成功解压？")
                .AppendLine("- 如何重现问题？")
                .AppendLine()
                .AppendLine("未自动附加压缩包、日志、完整路径或密码。")
                .ToString();
            uri=IssuesUrl+"?title="+Uri.EscapeDataString("解压失败：."+extension)+"&body="+Uri.EscapeDataString(body);
            if(uri.Length<=MaxIssueUriLength||message.Length==0)break;
            if(message.Length==1){message="";continue;}
            var shorter=message[..Math.Max(0,message.Length*3/4)];
            if(shorter.Length>0&&char.IsHighSurrogate(shorter[^1]))shorter=shorter[..^1];
            message=shorter+"…";
        } while(true);
        return uri;
    }

    private static string Short(string value)=>string.IsNullOrWhiteSpace(value)?"unknown":value.Replace("\r"," ").Replace("\n"," ").Trim();
}
