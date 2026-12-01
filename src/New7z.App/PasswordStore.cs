using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using New7z.Core;

namespace New7z.App;

public sealed record SavedArchivePassword(string ArchivePath,string Password,DateTime UpdatedAtUtc)
{
    public string FileName=>Path.GetFileName(ArchivePath);
}

internal sealed class PasswordRecord
{
    public string ArchivePath{get;set;}="";
    public string Password{get;set;}="";
    public DateTime UpdatedAtUtc{get;set;}
}

/// <summary>Stores archive passwords in a DPAPI-protected, per-Windows-user file.</summary>
public static class PasswordStore
{
    private static readonly string StorePath=Path.Combine(UserSettings.Folder,"passwords.dat");
    private static readonly System.Text.Json.Serialization.Metadata.JsonTypeInfo<List<PasswordRecord>> PasswordRecordsTypeInfo=
        (System.Text.Json.Serialization.Metadata.JsonTypeInfo<List<PasswordRecord>>)AppJsonContext.Default.GetTypeInfo(typeof(List<PasswordRecord>))!;

    public static string? Find(string archivePath)
    {
        var fullPath=NormalizePath(archivePath);
        using var gate=AcquireGate();
        return Load().FirstOrDefault(entry=>SamePath(entry.ArchivePath,fullPath))?.Password;
    }

    public static IReadOnlyList<SavedArchivePassword> ReadAll()
    {
        using var gate=AcquireGate();
        return Load().Select(entry=>new SavedArchivePassword(entry.ArchivePath,entry.Password,entry.UpdatedAtUtc))
            .OrderBy(entry=>entry.FileName,StringComparer.CurrentCultureIgnoreCase).ThenBy(entry=>entry.ArchivePath,StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public static void Remember(string archivePath,string? password)
    {
        if(string.IsNullOrEmpty(password))return;
        var fullPath=NormalizePath(archivePath);
        using var gate=AcquireGate();
        var entries=Load();
        entries.RemoveAll(entry=>SamePath(entry.ArchivePath,fullPath));
        entries.Add(new(){ArchivePath=fullPath,Password=password,UpdatedAtUtc=DateTime.UtcNow});
        Save(entries);
    }

    public static void Forget(string archivePath)
    {
        var fullPath=NormalizePath(archivePath);
        using var gate=AcquireGate();
        var entries=Load();
        if(entries.RemoveAll(entry=>SamePath(entry.ArchivePath,fullPath))>0)Save(entries);
    }

    private static string NormalizePath(string path)=>Path.GetFullPath(ArchiveFormats.NormalizeVolumePath(path));
    private static bool SamePath(string left,string right)=>string.Equals(left,right,StringComparison.OrdinalIgnoreCase);

    private static List<PasswordRecord> Load()
    {
        if(!File.Exists(StorePath))return [];
        var protectedBytes=File.ReadAllBytes(StorePath);
        byte[]? clearBytes=null;
        try
        {
            clearBytes=Unprotect(protectedBytes);
            return JsonSerializer.Deserialize(clearBytes,PasswordRecordsTypeInfo)??[];
        }
        finally
        {
            CryptographicOperations.ZeroMemory(protectedBytes);
            if(clearBytes!=null)CryptographicOperations.ZeroMemory(clearBytes);
        }
    }

    private static void Save(List<PasswordRecord> entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
        var clearBytes=JsonSerializer.SerializeToUtf8Bytes(entries,PasswordRecordsTypeInfo);
        byte[]? protectedBytes=null;
        var temporary=StorePath+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            protectedBytes=Protect(clearBytes);
            File.WriteAllBytes(temporary,protectedBytes);
            File.Move(temporary,StorePath,true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clearBytes);
            if(protectedBytes!=null)CryptographicOperations.ZeroMemory(protectedBytes);
            if(File.Exists(temporary))File.Delete(temporary);
        }
    }

    private static FileStream AcquireGate()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
        var deadline=Environment.TickCount64+5000;
        while(true)
        {
            try{return new FileStream(StorePath+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
            catch(IOException) when(Environment.TickCount64<deadline){Thread.Sleep(20);}
        }
    }

    private static byte[] Protect(byte[] clearBytes)
    {
        var input=CreateBlob(clearBytes);
        try
        {
            if(!CryptProtectData(ref input,"New7z archive passwords",IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,1,out var output))
                throw new CryptographicException(Marshal.GetLastWin32Error());
            return CopyAndFree(output);
        }
        finally{FreeBlob(input);}
    }

    private static byte[] Unprotect(byte[] protectedBytes)
    {
        var input=CreateBlob(protectedBytes);
        try
        {
            if(!CryptUnprotectData(ref input,out var description,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,1,out var output))
                throw new CryptographicException(Marshal.GetLastWin32Error());
            if(description!=IntPtr.Zero)LocalFree(description);
            return CopyAndFree(output);
        }
        finally{FreeBlob(input);}
    }

    private static DataBlob CreateBlob(byte[] bytes)
    {
        var memory=Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes,0,memory,bytes.Length);
        return new(){Length=bytes.Length,Data=memory};
    }

    private static byte[] CopyAndFree(DataBlob blob)
    {
        try{var result=new byte[blob.Length];Marshal.Copy(blob.Data,result,0,blob.Length);return result;}
        finally{if(blob.Data!=IntPtr.Zero)LocalFree(blob.Data);}
    }

    private static void FreeBlob(DataBlob blob)
    {
        if(blob.Data==IntPtr.Zero)return;
        if(blob.Length>0)
        {
            var zeros=new byte[blob.Length];
            Marshal.Copy(zeros,0,blob.Data,zeros.Length);
            CryptographicOperations.ZeroMemory(zeros);
        }
        Marshal.FreeHGlobal(blob.Data);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob{public int Length;public IntPtr Data;}

    [DllImport("crypt32.dll",SetLastError=true,CharSet=CharSet.Unicode)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(ref DataBlob input,string description,IntPtr entropy,IntPtr reserved,IntPtr prompt,uint flags,out DataBlob output);

    [DllImport("crypt32.dll",SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(ref DataBlob input,out IntPtr description,IntPtr entropy,IntPtr reserved,IntPtr prompt,uint flags,out DataBlob output);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

}
