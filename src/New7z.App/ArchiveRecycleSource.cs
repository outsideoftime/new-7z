using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using static New7z.Core.Loc;

namespace New7z.App;

internal sealed class ArchiveRecycleSource : IDisposable
{
    private readonly string path;
    private readonly SafeFileHandle? handle;

    internal ArchiveRecycleSource(string path)
    {
        this.path=path;
        // Keep the extracted file open against writes and let the Shell verify its identity.
        try{handle=File.OpenHandle(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);}
        catch(IOException){}
        catch(UnauthorizedAccessException){}
    }

    internal static string EnabledHint=>T("完整解压后会将原压缩包移到回收站，分卷压缩包会保留。","After a complete extraction, the source archive goes to the Recycle Bin. Split archives are kept.");
    internal string FailureMessage=>T($"解压已完成，但无法将「{Path.GetFileName(path)}」移到回收站。",$"Extraction completed, but “{Path.GetFileName(path)}” could not be moved to the Recycle Bin.");

    internal async Task<bool> TryRecycleAsync(CancellationToken cancellation)
    {
        var source=handle;
        if(source==null||cancellation.IsCancellationRequested)return false;
        var completion=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var thread=new Thread(()=>
            {
                try{completion.SetResult(NzRecycleArchive(path,source,()=>cancellation.IsCancellationRequested?1:0)==0);}
                catch(Exception){completion.SetResult(false);}
            }){IsBackground=true};
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }
        catch(Exception){return false;}
        return await completion.Task;
    }

    public void Dispose()=>handle?.Dispose();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int CancellationCheck();

    [DllImport("New7z.Native.dll",CharSet=CharSet.Unicode,CallingConvention=CallingConvention.Cdecl,ExactSpelling=true)]
    private static extern int NzRecycleArchive(string path,SafeFileHandle source,CancellationCheck isCancelled);
}
