namespace New7z.Core;

public static class ShellIntegration
{
    public static void NotifyAssociationsChanged()=>NativeMethods.NotifyShellAssociationsChanged();

    public static void NotifyDirectoryUpdated(string path)
    {
        const uint updateDirectory=0x00001000; // SHCNE_UPDATEDIR
        const uint flushNoWait=0x3000; // SHCNF_FLUSHNOWAIT
        const uint unicodePath=0x0005; // SHCNF_PATHW
        const int maxPath=260;
        var fullPath=Path.GetFullPath(path);
        if(fullPath.Length<maxPath)
        {
            NativeMethods.SHChangeNotifyPath(updateDirectory,flushNoWait|unicodePath,fullPath,IntPtr.Zero);
            return;
        }

        // SHCNF_PATHW is limited to MAX_PATH. Use a Shell item ID for longer paths.
        if(NativeMethods.SHParseDisplayName(fullPath,IntPtr.Zero,out var item,0,IntPtr.Zero)<0)return;
        try{if(item!=IntPtr.Zero)NativeMethods.SHChangeNotify(updateDirectory,flushNoWait,item,IntPtr.Zero);}
        finally{System.Runtime.InteropServices.Marshal.FreeCoTaskMem(item);}
    }
}
