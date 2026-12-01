using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using static New7z.Core.Loc;

namespace New7z.App;

// Compact chooser that fills a password box from the remembered-password store.
internal static class SavedPasswordPicker
{
    internal static HyperlinkButton? Create(PasswordBox target)
    {
        IReadOnlyList<SavedArchivePassword> saved;
        try { saved=PasswordStore.ReadAll(); }
        catch { return null; }
        if(saved.Count==0)return null;
        var flyout=new MenuFlyout{Placement=FlyoutPlacementMode.BottomEdgeAlignedLeft};
        foreach(var entry in saved)
        {
            var item=new MenuFlyoutItem{Text=entry.FileName};
            ToolTipService.SetToolTip(item,entry.ArchivePath);
            item.Click+=(_,_)=>target.Password=entry.Password;
            flyout.Items.Add(item);
        }
        var button=new HyperlinkButton{Content=T("从已保存密码中选择","Choose a saved password"),Padding=new Thickness(0),HorizontalAlignment=HorizontalAlignment.Left};
        button.Click+=(_,_)=>FlyoutBase.ShowAttachedFlyout(button);
        FlyoutBase.SetAttachedFlyout(button,flyout);
        return button;
    }
}
