namespace New7z.Core;

internal sealed record CompressedTar(string FilePath,bool CanRecycleSource)
{
    internal static string TemporaryPath(string id)=>Path.Combine(SharedShellStorage.TempFolder,"New7z-tar-"+id+".tar");

    // The TAR handler needs a seekable stream. Keep the expanded bytes on disk and let
    // the caller remove them after the worker exits, including on cancellation or a crash.
    internal static async Task<CompressedTar?> OpenAsync(NativeArchiveEngine engine,string source,string id,string? password,IProgress<EngineProgress> progress,CancellationToken cancellation)
    {
        var temp=TemporaryPath(id);
        NativeArchiveEngine.EnsureNoReparse(temp);
        Directory.CreateDirectory(Path.GetDirectoryName(temp)!);
        var limit=ExtractionLimits.Default.MaxFileBytes;
        var canRecycle=true;
        if(StreamArchive.Matches(source))
        {
            await Task.Run(()=>
            {
                using var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                StreamArchive.Copy(source,output,limit,cancellation,progress);
            },cancellation).ConfigureAwait(false);
        }
        else
        {
            var entries=await engine.ListAsync(source,password,cancellation).ConfigureAwait(false);
            if(entries.Count!=1||entries[0].IsDirectory||entries[0].IsLink)return null;
            canRecycle=await engine.ExtractPayloadAsync(source,entries[0],temp,password,limit,progress,cancellation).ConfigureAwait(false);
        }
        return await engine.IsTarAsync(temp,cancellation).ConfigureAwait(false)?new(temp,canRecycle):null;
    }
}
