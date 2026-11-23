using System.Security.Cryptography;
using System.Text;

namespace Cratebase.Import;

public sealed class DjLibraryPreferences
{
    public const string StateKey="dj-library-setup-v1";
    public bool Configured {get;set;}
    public string Primary {get;set;}="Traktor";
    public string? TraktorPath {get;set;}
    public string? VirtualDjPath {get;set;}
    public bool WatchChanges {get;set;}=true;
    public Dictionary<string,string> ImportedStamps {get;set;}=[];
    public Dictionary<string,int> PreservedConflicts {get;set;}=[];
}
public sealed record DjLibrarySource(string Kind,string Path,long Bytes,DateTime ModifiedUtc,string Stamp)
{
    public override string ToString()=>$"{Path} · {Bytes/1_000_000.0:0.0} MB · {ModifiedUtc.ToLocalTime():dd.MM.yyyy HH:mm}";
}
public static class DjLibraryDiscovery
{
    public static IReadOnlyList<DjLibrarySource> Discover(string documents,string localAppData,string roamingAppData,IEnumerable<(string Kind,string? Path)>? configured=null)
    {
        var candidates=new List<(string Kind,string? Path)>();var ni=System.IO.Path.Combine(documents,"Native Instruments");
        try{if(Directory.Exists(ni))foreach(var dir in Directory.GetDirectories(ni,"Traktor*"))candidates.Add(("Traktor",System.IO.Path.Combine(dir,"collection.nml")));}catch(IOException){}catch(UnauthorizedAccessException){}
        foreach(var folder in new[]{documents,localAppData,roamingAppData}.Distinct(StringComparer.OrdinalIgnoreCase))candidates.Add(("VirtualDJ",System.IO.Path.Combine(folder,"VirtualDJ","database.xml")));
        if(configured!=null)candidates.AddRange(configured);
        return candidates.Where(c=>!string.IsNullOrWhiteSpace(c.Path)).DistinctBy(c=>c.Path,StringComparer.OrdinalIgnoreCase).Select(c=>Inspect(c.Kind,c.Path!)).Where(s=>s!=null).Cast<DjLibrarySource>().OrderByDescending(s=>s.ModifiedUtc).ToArray();
    }
    public static DjLibrarySource? Inspect(string kind,string path)
    {
        try
        {
            var info=new FileInfo(path);if(!info.Exists)return null;var directory=info.DirectoryName!;var modified=info.LastWriteTimeUtc;
            var entries=new List<string>{$"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}"};
            if(kind=="VirtualDJ")
            {
                var options=new EnumerationOptions{RecurseSubdirectories=true,IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint};
                foreach(var name in new[]{"MyLists","My Lists","Folders","Playlists","History"})
                {
                    var folder=System.IO.Path.Combine(directory,name);if(!Directory.Exists(folder))continue;
                    foreach(var file in new DirectoryInfo(folder).EnumerateFiles("*",options))
                    {
                        if(System.IO.Path.GetExtension(file.Name).ToLowerInvariant() is not (".xml" or ".vdjfolder" or ".m3u" or ".m3u8"))continue;
                        entries.Add($"{file.FullName}|{file.Length}|{file.LastWriteTimeUtc.Ticks}");if(file.LastWriteTimeUtc>modified)modified=file.LastWriteTimeUtc;
                    }
                }
            }
            var stamp=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n',entries.Order(StringComparer.OrdinalIgnoreCase)))));
            return new(kind,info.FullName,info.Length,modified,stamp);
        }
        catch(IOException){return null;}catch(UnauthorizedAccessException){return null;}catch(ArgumentException){return null;}
    }
}
