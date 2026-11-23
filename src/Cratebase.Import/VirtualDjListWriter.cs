using System.Globalization;
using System.Text;
using System.Xml;
using Cratebase.Core.Models;

namespace Cratebase.Import;

public static class VirtualDjListWriter
{
    public static async Task WriteAsync(string destination,IReadOnlyList<Track> tracks,IReadOnlyList<LibraryRoot> roots,CancellationToken ct=default)
    {
        var full=Path.GetFullPath(destination);if(!Path.GetExtension(full).Equals(".vdjfolder",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("VirtualDJ-Listenexport benötigt eine separate .vdjfolder-Datei.");var temporary=full+"."+Guid.NewGuid().ToString("N")+".partial";
        var paths=roots.ToDictionary(r=>r.Id,r=>r.Path);
        try
        {
            using(var writer=XmlWriter.Create(temporary,new(){Async=true,Encoding=new UTF8Encoding(false),Indent=true}))
            {
                await writer.WriteStartDocumentAsync();await writer.WriteStartElementAsync(null,"VirtualFolder",null);
                await writer.WriteAttributeStringAsync(null,"ordered",null,"yes");await writer.WriteAttributeStringAsync(null,"noDuplicates",null,"yes");await writer.WriteAttributeStringAsync(null,"singleDrive",null,"no");
                var index=0;
                foreach(var track in tracks.DistinctBy(t=>t.Id))
                {
                    ct.ThrowIfCancellationRequested();
                    if(!paths.TryGetValue(track.LibraryRootId,out var root))throw new IOException("Bibliotheksordner fehlt für "+track.DisplayTitle);
                    var path=Path.GetFullPath(Path.Combine(root,track.RelativePath));var relative=Path.GetRelativePath(root,path);
                    if(Path.IsPathRooted(relative)||relative==".."||relative.StartsWith(".."+Path.DirectorySeparatorChar,StringComparison.Ordinal))throw new IOException("Trackpfad liegt außerhalb des Musikordners.");
                    await writer.WriteStartElementAsync(null,"song",null);
                    foreach(var pair in new Dictionary<string,string?>{{"path",path},{"size",track.FileSizeBytes>0?track.FileSizeBytes.ToString(CultureInfo.InvariantCulture):null},{"artist",track.Artist},{"title",track.Title},{"songlength",(track.DurationMs/1000.0).ToString("0.000",CultureInfo.InvariantCulture)},{"bpm",track.Bpm?.ToString(CultureInfo.InvariantCulture)},{"key",track.MusicalKey},{"idx",(index++).ToString(CultureInfo.InvariantCulture)}})
                        if(pair.Value!=null)await writer.WriteAttributeStringAsync(null,pair.Key,null,pair.Value);
                    await writer.WriteEndElementAsync();
                }
                await writer.WriteEndElementAsync();await writer.WriteEndDocumentAsync();
            }
            ct.ThrowIfCancellationRequested();File.Move(temporary,full,true);
        }
        finally{if(File.Exists(temporary))File.Delete(temporary);}
    }
}
