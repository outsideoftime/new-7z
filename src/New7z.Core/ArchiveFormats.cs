namespace New7z.Core;

/// <summary>File extensions handled by the bundled 7-Zip decoder or New7z's stream decoders.</summary>
public static class ArchiveFormats
{
    public static IReadOnlyList<string> FileExtensions {get;}=Array.AsReadOnly(new[]
    {
        ".7z", ".001", ".002", ".lzma", ".lzma86", ".xz", ".txz",
        ".zip", ".wim", ".apfs", ".ar", ".arj", ".cab", ".chm", ".cpio", ".cramfs",
        ".dmg", ".ext", ".fat", ".gpt", ".hfs", ".ihex", ".iso", ".lzh", ".lha", ".mbr",
        ".msi", ".nsis", ".ntfs", ".qcow2", ".rar", ".rpm", ".squashfs", ".udf", ".uefi",
        ".vdi", ".vhd", ".vhdx", ".vmdk", ".xar", ".z", ".gz", ".tgz", ".bz2", ".tbz", ".tbz2",
        ".tar", ".gzip", ".bzip2", ".zst", ".zstd", ".tzst", ".lz4"
    });

    public static bool MatchesPath(string path)
    {
        var extension=Path.GetExtension(path);
        return FileExtensions.Contains(extension,StringComparer.OrdinalIgnoreCase)||TryGetVolumeFormat(path,out _);
    }

    internal static bool IsCompressedTarPath(string path)
    {
        var extension=Path.GetExtension(path).ToLowerInvariant();
        return extension is ".tgz" or ".tbz" or ".tbz2" or ".txz" or ".tzst" ||
            (extension is ".gz" or ".gzip" or ".bz2" or ".bzip2" or ".xz" or ".z" or ".lzma" or ".lzma86" or ".zst" or ".zstd" or ".lz4")
            && path[..^extension.Length].EndsWith(".tar",StringComparison.OrdinalIgnoreCase);
    }

    public static string IconFormatForPath(string path)
    {
        if(TryGetVolumeFormat(path,out var format))return format.TrimStart('.');
        return Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
    }

    public static string NormalizeVolumePath(string path)
    {
        if(!TryGetVolumeFormat(path,out _))return path;
        var name=Path.GetFileName(path);var extension=Path.GetExtension(name);
        var baseName=name[..^extension.Length];
        return Path.Combine(Path.GetDirectoryName(path)??"",baseName+".001");
    }

    private static bool TryGetVolumeFormat(string path,out string formatExtension)
    {
        formatExtension="";
        var name=Path.GetFileName(path);var volume=Path.GetExtension(name);
        if(volume.Length<4||!volume[1..].All(char.IsDigit))return false;
        var baseName=name[..^volume.Length];var extension=Path.GetExtension(baseName);
        if(!FileExtensions.Contains(extension,StringComparer.OrdinalIgnoreCase)||extension is ".001" or ".002")return false;
        formatExtension=extension;return true;
    }
}
