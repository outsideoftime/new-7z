using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using New7z.Core;
using Windows.Graphics.Imaging;
using Windows.Security.Cryptography;

namespace New7z.App;

internal static class SystemFileIcons
{
    private const uint FileAttributeNormal=0x80;
    private const uint FileAttributeDirectory=0x10;
    private const uint ShellGetIcon=0x100;
    private const uint ShellUseFileAttributes=0x10;
    private const uint DibRgbColors=0;
    private const uint DibRgb=0;
    private const uint DrawIconNormal=3;
    private const int IconSize=48;
    private static readonly ConcurrentDictionary<string,Lazy<Task<ImageSource?>>> Cache=new(StringComparer.OrdinalIgnoreCase);

    internal static Task<ImageSource?> ForAsync(ArchiveEntry entry)
    {
        var extension=entry.IsDirectory?"<folder>":System.IO.Path.GetExtension(entry.Name);
        var key=extension.Length==0?"<file>":extension;
        return Cache.GetOrAdd(key,_=>new Lazy<Task<ImageSource?>>(()=>LoadAsync(key,entry.IsDirectory),LazyThreadSafetyMode.ExecutionAndPublication)).Value;
    }

    private static async Task<ImageSource?> LoadAsync(string extension,bool isDirectory)
    {
        try
        {
            // The shell can return no icon for some file types on the first calls after
            // process start while association handlers warm up; retry briefly before
            // falling back to the bundled file-type icon.
            for(var attempt=0;attempt<3;attempt++)
            {
                var pixels=await Task.Run(()=>ExtractPixels(extension,isDirectory));
                if(pixels==null)
                {
                    if(attempt<2)await Task.Delay(250);
                    continue;
                }
                var buffer=CryptographicBuffer.CreateFromByteArray(pixels);
                using var bitmap=SoftwareBitmap.CreateCopyFromBuffer(buffer,BitmapPixelFormat.Bgra8,IconSize,IconSize,BitmapAlphaMode.Premultiplied);
                var source=new SoftwareBitmapSource();
                await source.SetBitmapAsync(bitmap);
                return source;
            }
            Trace(extension+" no icon after retries");
            return null;
        }
        catch(Exception ex){Trace(extension+" load: "+ex);return null;}
    }
    // Opt-in diagnostics: set NEW7Z_ICON_DEBUG=1 to record why a system icon was skipped.
    private static void Trace(string message)
    {
        if(Environment.GetEnvironmentVariable("NEW7Z_ICON_DEBUG")!="1")return;
        try{System.IO.File.AppendAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(),"new7z-icon-debug.log"),DateTimeOffset.Now.ToString("o")+" "+message+Environment.NewLine);}catch{}
    }

    private static byte[]? ExtractPixels(string extension,bool isDirectory)
    {
        var pseudoName=isDirectory?"New7zFolder":extension=="<file>"?"New7zFile":"New7zFile"+extension;
        var attributes=isDirectory?FileAttributeDirectory:FileAttributeNormal;
        var information=new ShellFileInfo();
        _=SHGetFileInfo(pseudoName,attributes,out information,(uint)Marshal.SizeOf<ShellFileInfo>(),ShellGetIcon|ShellUseFileAttributes);
        if(information.Icon==IntPtr.Zero)return null;
        IntPtr dc=IntPtr.Zero,bitmap=IntPtr.Zero,previous=IntPtr.Zero;
        try
        {
            dc=CreateCompatibleDC(IntPtr.Zero);
            if(dc==IntPtr.Zero)return null;
            var info=new BitmapInfo{Header=new BitmapInfoHeader{Size=(uint)Marshal.SizeOf<BitmapInfoHeader>(),Width=IconSize,Height=-IconSize,Planes=1,BitCount=32,Compression=DibRgb}};
            bitmap=CreateDIBSection(dc,ref info,DibRgbColors,out var bits,IntPtr.Zero,0);
            if(bitmap==IntPtr.Zero||bits==IntPtr.Zero)return null;
            previous=SelectObject(dc,bitmap);
            var pixels=new byte[IconSize*IconSize*4];
            Marshal.Copy(pixels,0,bits,pixels.Length);
            if(!DrawIconEx(dc,0,0,information.Icon,IconSize,IconSize,0,IntPtr.Zero,DrawIconNormal))return null;
            Marshal.Copy(bits,pixels,0,pixels.Length);
            return pixels;
        }
        finally
        {
            if(previous!=IntPtr.Zero&&dc!=IntPtr.Zero)SelectObject(dc,previous);
            if(bitmap!=IntPtr.Zero)DeleteObject(bitmap);
            if(dc!=IntPtr.Zero)DeleteDC(dc);
            DestroyIcon(information.Icon);
        }
    }

    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct ShellFileInfo
    {
        public IntPtr Icon;
        public int IconIndex;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string? DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=80)] public string? TypeName;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width,Height;
        public ushort Planes,BitCount;
        public uint Compression,ImageSize;
        public int XPelsPerMeter,YPelsPerMeter;
        public uint ColorsUsed,ColorsImportant;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public BitmapInfoHeader Header;
        public uint Color;
    }

    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] private static extern IntPtr SHGetFileInfo(string path,uint attributes,out ShellFileInfo info,uint size,uint flags);
    [DllImport("user32.dll",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool DrawIconEx(IntPtr dc,int x,int y,IntPtr icon,int width,int height,uint step,IntPtr brush,uint flags);
    [DllImport("gdi32.dll",SetLastError=true)] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll",SetLastError=true)] private static extern IntPtr CreateDIBSection(IntPtr dc,ref BitmapInfo info,uint usage,out IntPtr bits,IntPtr section,uint offset);
    [DllImport("gdi32.dll",SetLastError=true)] private static extern IntPtr SelectObject(IntPtr dc,IntPtr value);
    [DllImport("gdi32.dll",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteObject(IntPtr value);
}
