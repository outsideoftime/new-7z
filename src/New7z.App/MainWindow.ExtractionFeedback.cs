using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using static New7z.Core.Loc;

namespace New7z.App;

public sealed partial class MainWindow
{
    private async Task ReportExtractionFailureAsync(string archive,string error,int hresult)
    {
        var result=await ExtractionFeedbackDialog.ShowAsync(Root.XamlRoot,Root.RequestedTheme,archive,error,hresult);
        if(result==false)Notify(T("无法打开 GitHub 反馈表单。请手动访问 github.com/outsideoftime/new-7z/issues/new","Could not open the GitHub feedback form. Visit github.com/outsideoftime/new-7z/issues/new manually."),InfoBarSeverity.Warning);
    }
}
