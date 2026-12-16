using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using New7z.Core;

namespace New7z.App;

internal static class SystemFileIcons
{
    private const uint FileAttributeNormal=0x80;
    private const uint FileAttributeDirectory=0x10;
    private const uint ShellGetIcon=0x100;
    private const uint ShellUseFileAttributes=0x10;
    private const uint ShellSystemIconIndex=0x4000;
    private const int ShellLarge=0;
    private const int ShellExtraLarge=2;
    private const int ShellJumbo=4;
    private const int ImageListGetIconSlot=10;
    private const int ImageListGetIconSizeSlot=16;
    private const uint DibRgbColors=0;
    private const uint DibRgb=0;
    private const uint DrawIconMask=1;
    private const uint DrawIconNormal=3;
    private const int CacheCapacity=128;
    private static readonly Guid ImageListId=new("46EB5926-582E-4017-9FDF-E8998DAA0950");
    private static readonly Dictionary<string,Task<ImageSource?>> Cache=new(StringComparer.OrdinalIgnoreCase);
    private static readonly Queue<string> CacheOrder=new();
    private sealed record IconPixels(byte[] Bytes,int Width,int Height);

    // Archive rows request their WinUI image sources on the UI thread.
    internal static Task<ImageSource?> ForAsync(ArchiveEntry entry,bool preferJumbo)
    {
        var extension=entry.IsDirectory?"<folder>":System.IO.Path.GetExtension(entry.Name);
        var key=extension.Length==0?"<file>":extension;
        var cacheKey=preferJumbo?"jumbo:"+key:key;
        if(Cache.TryGetValue(cacheKey,out var cached))return cached;

        var load=LoadAsync(key,entry.IsDirectory,preferJumbo);
        Cache.Add(cacheKey,load);
        CacheOrder.Enqueue(cacheKey);
        if(CacheOrder.Count>CacheCapacity)Cache.Remove(CacheOrder.Dequeue());
        return load;
    }

    private static async Task<ImageSource?> LoadAsync(string extension,bool isDirectory,bool preferJumbo)
    {
        try
        {
            // The shell can return no icon for some file types on the first calls after
            // process start while association handlers warm up; retry briefly before
            // falling back to the bundled file-type icon.
            for(var attempt=0;attempt<3;attempt++)
            {
                var pixels=await Task.Run(()=>ExtractPixels(extension,isDirectory,preferJumbo));
                if(pixels==null)
                {
                    if(attempt<2)await Task.Delay(250);
                    continue;
                }
                // WinUI owns this pixel buffer for as long as the image source is in use.
                var source=new WriteableBitmap(pixels.Width,pixels.Height);
                using(var buffer=source.PixelBuffer.AsStream())buffer.Write(pixels.Bytes,0,pixels.Bytes.Length);
                source.Invalidate();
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

    private static IconPixels? ExtractPixels(string extension,bool isDirectory,bool preferJumbo)
    {
        var pseudoName=isDirectory?"New7zFolder":extension=="<file>"?"New7zFile":"New7zFile"+extension;
        var attributes=isDirectory?FileAttributeDirectory:FileAttributeNormal;
        var infoSize=(uint)Marshal.SizeOf<ShellFileInfo>();
        Marshal.ThrowExceptionForHR(CoInitializeEx(IntPtr.Zero,0)); // COINIT_MULTITHREADED
        try
        {
            if(SHGetFileInfo(pseudoName,attributes,out var information,infoSize,ShellSystemIconIndex|ShellUseFileAttributes)!=IntPtr.Zero)
            {
                if(preferJumbo&&ReadShellImageList(ShellJumbo,information.IconIndex) is {} jumbo&&HasJumboArtwork(jumbo))return jumbo;
                var pixels=ReadShellImageList(ShellExtraLarge,information.IconIndex)??ReadShellImageList(ShellLarge,information.IconIndex);
                if(pixels!=null)return pixels;
            }

            _=SHGetFileInfo(pseudoName,attributes,out information,infoSize,ShellGetIcon|ShellUseFileAttributes);
            return RenderIcon(information.Icon,48,48);
        }
        finally{CoUninitialize();}
    }

    private static IconPixels? ReadShellImageList(int size,int index)
    {
        if(SHGetImageList(size,in ImageListId,out var list)<0||list==IntPtr.Zero)return null;
        try
        {
            // Use the IImageList interface returned by Shell32 and release its COM reference here.
            var vtable=Marshal.ReadIntPtr(list);
            var getSize=Marshal.GetDelegateForFunctionPointer<GetImageListIconSize>(Marshal.ReadIntPtr(vtable,ImageListGetIconSizeSlot*IntPtr.Size));
            if(getSize(list,out var width,out var height)<0||width<=0||height<=0)return null;
            var getIcon=Marshal.GetDelegateForFunctionPointer<GetImageListIcon>(Marshal.ReadIntPtr(vtable,ImageListGetIconSlot*IntPtr.Size));
            const uint transparent=1; // ILD_TRANSPARENT
            if(getIcon(list,index,transparent,out var icon)<0)return null;
            return RenderIcon(icon,width,height);
        }
        finally{Marshal.Release(list);}
    }

    private static bool HasJumboArtwork(IconPixels icon)
    {
        // The jumbo list can place a legacy small icon inside an otherwise transparent tile.
        var left=icon.Width;
        var top=icon.Height;
        var right=-1;
        var bottom=-1;
        for(var y=0;y<icon.Height;y++)
        for(var x=0;x<icon.Width;x++)
        {
            if(icon.Bytes[(y*icon.Width+x)*4+3]==0)continue;
            left=Math.Min(left,x);
            top=Math.Min(top,y);
            right=Math.Max(right,x);
            bottom=y;
        }
        return right-left+1>=icon.Width/2||bottom-top+1>=icon.Height/2;
    }

    private static IconPixels? RenderIcon(IntPtr icon,int width,int height)
    {
        if(icon==IntPtr.Zero)return null;
        IntPtr dc=IntPtr.Zero,bitmap=IntPtr.Zero,previous=IntPtr.Zero;
        try
        {
            dc=CreateCompatibleDC(IntPtr.Zero);
            if(dc==IntPtr.Zero)return null;
            var info=new BitmapInfo{Header=new BitmapInfoHeader{Size=(uint)Marshal.SizeOf<BitmapInfoHeader>(),Width=width,Height=-height,Planes=1,BitCount=32,Compression=DibRgb}};
            bitmap=CreateDIBSection(dc,ref info,DibRgbColors,out var bits,IntPtr.Zero,0);
            if(bitmap==IntPtr.Zero||bits==IntPtr.Zero)return null;
            previous=SelectObject(dc,bitmap);
            if(previous==IntPtr.Zero)return null;
            var pixels=new byte[checked(width*height*4)];
            Marshal.Copy(pixels,0,bits,pixels.Length);
            if(!DrawIconEx(dc,0,0,icon,width,height,0,IntPtr.Zero,DrawIconNormal)||!GdiFlush())return null;
            Marshal.Copy(bits,pixels,0,pixels.Length);
            for(var alpha=3;alpha<pixels.Length;alpha+=4)
            {
                if(pixels[alpha]!=0)return new IconPixels(pixels,width,height);
            }

            // Older icons carry transparency in their AND mask instead of in the pixel alpha.
            if(!DrawIconEx(dc,0,0,icon,width,height,0,IntPtr.Zero,DrawIconMask)||!GdiFlush())return null;
            var mask=new byte[pixels.Length];
            Marshal.Copy(bits,mask,0,mask.Length);
            var visible=false;
            for(var offset=0;offset<pixels.Length;offset+=4)
            {
                if(mask[offset]==0){pixels[offset+3]=255;visible=true;}
                else{pixels[offset]=0;pixels[offset+1]=0;pixels[offset+2]=0;}
            }
            return visible?new IconPixels(pixels,width,height):null;
        }
        finally
        {
            if(previous!=IntPtr.Zero&&dc!=IntPtr.Zero)SelectObject(dc,previous);
            if(bitmap!=IntPtr.Zero)DeleteObject(bitmap);
            if(dc!=IntPtr.Zero)DeleteDC(dc);
            DestroyIcon(icon);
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
    [DllImport("shell32.dll",ExactSpelling=true)] private static extern int SHGetImageList(int size,in Guid riid,out IntPtr list);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int GetImageListIcon(IntPtr list,int index,uint flags,out IntPtr icon);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int GetImageListIconSize(IntPtr list,out int width,out int height);
    [DllImport("ole32.dll")] private static extern int CoInitializeEx(IntPtr reserved,uint apartment);
    [DllImport("ole32.dll")] private static extern void CoUninitialize();
    [DllImport("user32.dll",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool DrawIconEx(IntPtr dc,int x,int y,IntPtr icon,int width,int height,uint step,IntPtr brush,uint flags);
    [DllImport("gdi32.dll",SetLastError=true)] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll",SetLastError=true)] private static extern IntPtr CreateDIBSection(IntPtr dc,ref BitmapInfo info,uint usage,out IntPtr bits,IntPtr section,uint offset);
    [DllImport("gdi32.dll",SetLastError=true)] private static extern IntPtr SelectObject(IntPtr dc,IntPtr value);
    [DllImport("gdi32.dll",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteObject(IntPtr value);
    [DllImport("gdi32.dll")] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool GdiFlush();
}
