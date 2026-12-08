using System.IO.Compression;
using System.Security.Cryptography;

namespace Cratebase.Analysis;

/// <summary>Official, pinned standalone offline processor; no global installation.</summary>
public sealed class ManagedRubberBandRuntime(string dataDirectory)
{
    public const string ArchiveSha256="F2D47FC64DBB42F6CC62EDF7933AC4FA89D8F0EF8B9CF97B6AFC263A7FE05644";
    public const string DownloadUrl="https://breakfastquay.com/files/releases/rubberband-4.0.0-gpl-executable-windows.zip";
    private static readonly SemaphoreSlim Gate=new(1,1);
    public string DirectoryPath=>Path.Combine(dataDirectory,"tools","rubberband-4.0.0");
    public string Executable=>Path.Combine(DirectoryPath,"rubberband.exe");
    public async Task<string> EnsureAsync(CancellationToken ct)
    {
        if(!OperatingSystem.IsWindows())return "rubberband";
        await Gate.WaitAsync(ct);
        try
        {
            async Task<bool> Valid(string name,string hash)
            {var file=Path.Combine(DirectoryPath,name);if(!File.Exists(file))return false;await using var input=File.OpenRead(file);return Convert.ToHexString(await SHA256.HashDataAsync(input,ct))==hash;}
            if(await Valid("rubberband.exe","D26D81E20F48EA33070E638F58BDEB6A61CE7F0946D8F2629F30441CAA2905D1")&&await Valid("sndfile.dll","4E3BD2DE8E1485110EAEBEF8E1239471F73D608773831C323BF528E05645655E")&&File.Exists(Path.Combine(DirectoryPath,"COPYING.txt")))return Executable;
            using var client=new HttpClient{Timeout=TimeSpan.FromMinutes(2)};var bytes=await client.GetByteArrayAsync(DownloadUrl,ct);
            if(bytes.Length>20000000||Convert.ToHexString(SHA256.HashData(bytes))!=ArchiveSha256)throw new IOException("Offline-Tempo-Laufzeit: SHA-256-Prüfung fehlgeschlagen.");
            Directory.CreateDirectory(DirectoryPath);using var zip=new ZipArchive(new MemoryStream(bytes),ZipArchiveMode.Read);
            foreach(var name in new[]{"rubberband.exe","sndfile.dll","COPYING.txt","README.txt"})
            {
                var entry=zip.Entries.Single(e=>e.FullName=="rubberband-4.0.0-gpl-executable-windows/"+name);
                var target=Path.Combine(DirectoryPath,name);var temporary=target+"."+Guid.NewGuid().ToString("N")+".partial";
                try{await using(var input=entry.Open())await using(var output=File.Create(temporary))await input.CopyToAsync(output,ct);File.Move(temporary,target,true);}finally{if(File.Exists(temporary))File.Delete(temporary);}
            }
            return Executable;
        }
        finally{Gate.Release();}
    }
}
