using System.Security.Cryptography;

namespace New7z.Core;

public static class FileHash
{
    private static readonly uint[] Crc32Table=CreateCrc32Table();

    public static async Task<string> ComputeAsync(string path,string algorithm,CancellationToken cancellation)
    {
        await using var stream=Open(path);
        return algorithm switch
        {
            "crc32"=>await Crc32Async(stream,cancellation),
            "sha1"=>await DigestAsync(stream,SHA1.Create(),cancellation),
            "sha256"=>await DigestAsync(stream,SHA256.Create(),cancellation),
            _=>throw new ArgumentOutOfRangeException(nameof(algorithm))
        };
    }

    private static FileStream Open(string path)=>new(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite,128*1024,FileOptions.Asynchronous|FileOptions.SequentialScan);

    private static async Task<string> Crc32Async(Stream stream,CancellationToken cancellation)
    {
        var crc=0xFFFFFFFFu;var buffer=new byte[128*1024];
        while(true)
        {
            var read=await stream.ReadAsync(buffer,cancellation);
            if(read==0)break;
            for(var i=0;i<read;i++)crc=Crc32Table[(crc^buffer[i])&0xFF]^(crc>>8);
        }
        return (~crc).ToString("X8");
    }

    private static async Task<string> DigestAsync(Stream stream,HashAlgorithm algorithm,CancellationToken cancellation)
    {
        using(algorithm)
        {
            var buffer=new byte[128*1024];
            while(true)
            {
                var read=await stream.ReadAsync(buffer,cancellation);
                if(read==0)break;
                algorithm.TransformBlock(buffer,0,read,null,0);
            }
            algorithm.TransformFinalBlock([],0,0);
            return Convert.ToHexString(algorithm.Hash!);
        }
    }

    private static uint[] CreateCrc32Table()
    {
        var table=new uint[256];
        for(uint i=0;i<256;i++)
        {
            var value=i;
            for(var bit=0;bit<8;bit++)value=(value&1)!=0?0xEDB88320u^(value>>1):value>>1;
            table[i]=value;
        }
        return table;
    }
}
