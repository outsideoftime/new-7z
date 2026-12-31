using System.Runtime.InteropServices;

namespace New7z.Core;

internal static class NativeMethods
{
    private const string Dll = "New7z.Native.dll";
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int ProgressCallback(ulong total, ulong done, IntPtr context);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int ExtractItemCallback(uint index, int stage, IntPtr context);
    internal delegate int CheckedBatchExtractor(string path,string? password,uint[] indices,string[] outputs,ulong[] limits,uint count,
        ExtractItemCallback itemCallback,ProgressCallback progress,IntPtr context,string[] expected,ulong maxTotalBytes);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int DragPrepareCallback(IntPtr progress,IntPtr context);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int DragPrepareThunk(IntPtr state,IntPtr progress,IntPtr context);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void DragReleaseCallback(IntPtr state);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, CharSet=CharSet.Unicode)] internal static extern int NzInitialize(string path);
    [DllImport("kernel32.dll",EntryPoint="GetFileAttributesW",CharSet=CharSet.Unicode,SetLastError=true)] internal static extern uint GetFileAttributes(string path);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)] internal static extern void NzFree(IntPtr data);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)] internal static extern void NzGetDragDiagnostics(out IntPtr text);

    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, CharSet=CharSet.Unicode)] internal static extern int NzCreateArchiveDragDataIsolated(IntPtr package,IntPtr owner,string archive,string? password,
        [MarshalAs(UnmanagedType.LPArray,ArraySubType=UnmanagedType.U4,SizeParamIndex=6)] uint[] indices,
        [MarshalAs(UnmanagedType.LPArray,ArraySubType=UnmanagedType.LPWStr,SizeParamIndex=6)] string[] outputs,uint count,
        [MarshalAs(UnmanagedType.LPArray,ArraySubType=UnmanagedType.LPWStr,SizeParamIndex=8)] string[] roots,uint rootCount,string tempPath,
        string title,DragPrepareThunk prepare,IntPtr state,DragReleaseCallback release,out IntPtr session);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)] internal static extern int NzArchiveDragResult(IntPtr session);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)] internal static extern int NzArchiveDragWasTransferred(IntPtr session);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)] internal static extern void NzReleaseArchiveDragData(IntPtr session);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, CharSet=CharSet.Unicode)] internal static extern int NzList(string path, string? password,uint metadataMask,out IntPtr json,ProgressCallback progress,IntPtr context);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, CharSet=CharSet.Unicode)] internal static extern int NzIsTar(string path,ProgressCallback progress,IntPtr context);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, CharSet=CharSet.Unicode)] internal static extern int NzComment(string path, string? password, out IntPtr comment, ProgressCallback progress, IntPtr context);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, CharSet=CharSet.Unicode)] internal static extern int NzExtract(string path, string? password, uint index, string? output, ulong limit, out IntPtr data, out ulong size, ProgressCallback progress, IntPtr context);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, CharSet=CharSet.Unicode)] internal static extern int NzExtractChecked(string path,string? password,uint index,string? output,ulong limit,out IntPtr data,out ulong size,ProgressCallback progress,IntPtr context,string expected);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, CharSet=CharSet.Unicode)] internal static extern int NzTestEntry(string path,string? password,uint index,ProgressCallback progress,IntPtr context,string expected);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, CharSet=CharSet.Unicode)] internal static extern int NzExtractBatch(string path,string? password,
        [MarshalAs(UnmanagedType.LPArray,ArraySubType=UnmanagedType.U4,SizeParamIndex=5)] uint[] indices,
        [MarshalAs(UnmanagedType.LPArray,ArraySubType=UnmanagedType.LPWStr,SizeParamIndex=5)] string[] outputs,
        [MarshalAs(UnmanagedType.LPArray,ArraySubType=UnmanagedType.U8,SizeParamIndex=5)] ulong[] limits,uint count,
        ExtractItemCallback itemCallback,ProgressCallback progress,IntPtr context);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, CharSet=CharSet.Unicode)] internal static extern int NzExtractBatchChecked(string path,string? password,
        [MarshalAs(UnmanagedType.LPArray,ArraySubType=UnmanagedType.U4,SizeParamIndex=5)] uint[] indices,
        [MarshalAs(UnmanagedType.LPArray,ArraySubType=UnmanagedType.LPWStr,SizeParamIndex=5)] string[] outputs,
        [MarshalAs(UnmanagedType.LPArray,ArraySubType=UnmanagedType.U8,SizeParamIndex=5)] ulong[] limits,uint count,
        ExtractItemCallback itemCallback,ProgressCallback progress,IntPtr context,
        [MarshalAs(UnmanagedType.LPArray,ArraySubType=UnmanagedType.LPWStr,SizeParamIndex=5)] string[] expected,ulong maxTotalBytes);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, CharSet=CharSet.Unicode)] internal static extern int NzExtractBatchForRecycle(string path,string? password,
        [MarshalAs(UnmanagedType.LPArray,ArraySubType=UnmanagedType.U4,SizeParamIndex=5)] uint[] indices,
        [MarshalAs(UnmanagedType.LPArray,ArraySubType=UnmanagedType.LPWStr,SizeParamIndex=5)] string[] outputs,
        [MarshalAs(UnmanagedType.LPArray,ArraySubType=UnmanagedType.U8,SizeParamIndex=5)] ulong[] limits,uint count,
        ExtractItemCallback itemCallback,ProgressCallback progress,IntPtr context,
        [MarshalAs(UnmanagedType.LPArray,ArraySubType=UnmanagedType.LPWStr,SizeParamIndex=5)] string[] expected,ulong maxTotalBytes);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, CharSet=CharSet.Unicode)] internal static extern int NzTest(string path, string? password, ProgressCallback progress, IntPtr context);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, CharSet=CharSet.Unicode)] internal static extern int NzCreate(string path, int format, int level, string? method, string? password, int encryptNames,
        [MarshalAs(UnmanagedType.LPArray, ArraySubType=UnmanagedType.LPWStr,SizeParamIndex=7)] string[] paths,
        [MarshalAs(UnmanagedType.LPArray, ArraySubType=UnmanagedType.LPWStr,SizeParamIndex=7)] string[] names, uint count, ProgressCallback progress, IntPtr context,ulong volumeSize);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, CharSet=CharSet.Unicode)] internal static extern int NzUpdate(string path, string output, string? password, int zip,
        [MarshalAs(UnmanagedType.LPArray, ArraySubType=UnmanagedType.U4,SizeParamIndex=5)] uint[] removeIndices, uint removeCount,
        [MarshalAs(UnmanagedType.LPArray, ArraySubType=UnmanagedType.LPWStr,SizeParamIndex=8)] string[] addPaths,
        [MarshalAs(UnmanagedType.LPArray, ArraySubType=UnmanagedType.LPWStr,SizeParamIndex=8)] string[] addNames, uint addCount, ProgressCallback progress, IntPtr context);
    [DllImport("shell32.dll")] internal static extern void SHChangeNotify(uint eventId,uint flags,IntPtr item1,IntPtr item2);
    [DllImport("shell32.dll",EntryPoint="SHChangeNotify",CharSet=CharSet.Unicode,ExactSpelling=true)]
    internal static extern void SHChangeNotifyPath(uint eventId,uint flags,string item1,IntPtr item2);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    internal static extern int SHParseDisplayName(string name,IntPtr bindContext,out IntPtr item,uint attributes,IntPtr attributesOut);

    internal static void NotifyShellAssociationsChanged()=>SHChangeNotify(0x08000000,0x1000,IntPtr.Zero,IntPtr.Zero);
}
