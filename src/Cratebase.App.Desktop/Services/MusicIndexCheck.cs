using Cratebase.Core.Abstractions;
using System.Text.Json;
using Cratebase.Core.Models;
using Cratebase.Data;
using Cratebase.Data.Repositories;
using Cratebase.Scanning;
using Cratebase.Tagging;
namespace Cratebase.App.Desktop.Services;
internal static class MusicIndexCheck
{
    public static async Task<int> RunAsync(string folder,string report)
    {
        folder=Path.GetFullPath(folder);if(!Directory.Exists(folder))throw new DirectoryNotFoundException(folder);
        var data=Environment.GetEnvironmentVariable("CRATEBASE_DATA_DIR")??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase");
        var factory=new SqliteConnectionFactory(Path.Combine(data,"cratebase.db"));DatabaseInitializer.EnsureCreated(factory);var tracks=new TrackRepository(factory);var roots=new LibraryRootRepository(factory);
        var root=(await roots.GetAllAsync()).Where(r=>folder.Equals(Path.GetFullPath(r.Path).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase)||folder.StartsWith(Path.GetFullPath(r.Path).TrimEnd('\\')+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)).OrderByDescending(r=>r.Path.Length).FirstOrDefault()??await roots.AddOrGetAsync(folder,"Musik");
        var progress=new IndexProgress(report,folder);try{await new LibraryScanner(tracks,roots,new TagLibTagReader()).ScanFolderAsync(root,folder,progress);progress.Done();return 0;}catch(Exception ex){progress.Error(ex.ToString());return 1;}
    }
    private sealed class IndexProgress(string path,string folder):IProgress<ScanProgress>
    {
        private DateTime last;private ScanProgress? current;
        public void Report(ScanProgress value){current=value;if(DateTime.UtcNow-last<TimeSpan.FromMilliseconds(750)&&value.CurrentRelativePath!=null)return;last=DateTime.UtcNow;Write("läuft",null);}
        public void Done()=>Write("fertig",null);public void Error(string error)=>Write("Fehler",error);
        private void Write(string status,string? error)
        {
            var temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{File.WriteAllText(temporary,JsonSerializer.Serialize(new{folder,status,error,progress=current,updated=DateTime.UtcNow}));File.Move(temporary,path,true);}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}finally{try{if(File.Exists(temporary))File.Delete(temporary);}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}}
        }
    }
}
