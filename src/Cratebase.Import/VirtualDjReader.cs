using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Cratebase.Core.Models;

namespace Cratebase.Import;

public sealed record VirtualDjSong(string Path,Track Metadata,IReadOnlyList<CuePoint> Cues);
public sealed record VirtualDjList(string Identity,string Name,string[] Groups,IReadOnlyList<string> Paths);
public static class VirtualDjReader
{
    private static readonly CultureInfo Culture=CultureInfo.InvariantCulture;
    private static XmlReader Open(string file)=>XmlReader.Create(file,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,IgnoreWhitespace=true});
    private static double Number(string? value)=>double.TryParse(value,NumberStyles.Float,Culture,out var n)&&double.IsFinite(n)?n:0;
    private static string? Attr(XElement? e,string name)=>(string?)e?.Attribute(name);
    public static string? ResolvePath(string value,string baseDirectory)
    {
        if(string.IsNullOrWhiteSpace(value))return null;
        if(Uri.TryCreate(value,UriKind.Absolute,out var uri)&&!uri.IsFile&&value.Contains("://",StringComparison.Ordinal))return null;
        if(uri?.IsFile==true)value=uri.LocalPath;
        // A root-relative path in a per-drive VirtualDJ database refers to that drive.
        if(OperatingSystem.IsWindows()&&value.StartsWith('\\')&&!value.StartsWith("\\\\",StringComparison.Ordinal))value=Path.GetPathRoot(baseDirectory)!.TrimEnd('\\')+value;
        try{return Path.GetFullPath(value,baseDirectory);}catch(ArgumentException){return null;}catch(NotSupportedException){return null;}
    }
    public static IEnumerable<VirtualDjSong> ReadDatabase(string file)
    {
        using var reader=Open(file);reader.MoveToContent();
        if(reader.Name!="VirtualDJ_Database")throw new InvalidDataException("Keine VirtualDJ-Datenbank: VirtualDJ_Database fehlt.");
        var more=reader.Read();
        while(more)
        {
            if(reader.NodeType!=XmlNodeType.Element||reader.Name!="Song"||reader.Depth!=1){more=reader.Read();continue;}
            var song=XElement.Parse(reader.ReadOuterXml());more=!reader.EOF;
            var path=ResolvePath(Attr(song,"FilePath")??"",Path.GetDirectoryName(Path.GetFullPath(file))!);if(path==null)continue;
            var tags=song.Element("Tags");var scan=song.Element("Scan");var infos=song.Element("Infos");
            var beat=Number(Attr(scan,"Bpm"));var bpm=beat>0?60/beat:Number(Attr(tags,"Bpm"));
            var track=new Track{Title=Attr(tags,"Title"),Artist=Attr(tags,"Author"),Album=Attr(tags,"Album"),GenreRaw=Attr(tags,"Genre"),MusicalKey=Attr(scan,"Key")??Attr(tags,"Key"),Comment=song.Element("Comment")?.Value,
                Bpm=bpm is >=20 and <=400?bpm:null,DurationMs=(int)Math.Clamp(Math.Round(Number(Attr(infos,"SongLength"))*1000),0,int.MaxValue),FileSizeBytes=(long)Math.Clamp(Number(Attr(song,"FileSize")),0,long.MaxValue),
                Rating=(int)Math.Clamp(Number(Attr(tags,"Stars")),0,5),PlayCount=(int)Math.Clamp(Number(Attr(infos,"PlayCount")),0,int.MaxValue),BitrateKbps=Number(Attr(infos,"Bitrate")) is >0 and <100000? (int)Number(Attr(infos,"Bitrate")):null,
                Year=Number(Attr(tags,"Year")) is >=1000 and <=9999?(int)Number(Attr(tags,"Year")):null,TrackNumber=Number(Attr(tags,"TrackNumber")) is >0 and <10000?(int)Number(Attr(tags,"TrackNumber")):null,Format=Path.GetExtension(path).TrimStart('.').ToLowerInvariant()};
            var cues=new List<CuePoint>();
            foreach(var poi in song.Elements("Poi"))
            {
                if(!double.TryParse(Attr(poi,"Pos"),NumberStyles.Float,Culture,out var seconds)||!double.IsFinite(seconds)||seconds<0||seconds>int.MaxValue/1000.0)continue;
                var type=Attr(poi,"Type");var mapped=type switch{"cue"=>"hot_cue","beatgrid"=>"grid_marker","loop"=>"loop",_=>"other"};
                var slot=Number(Attr(poi,"Num"));cues.Add(new(){Type=mapped,PositionMs=(long)Math.Round(seconds*1000),Label=Attr(poi,"Name")??type,SlotIndex=type=="cue"&&slot>=1&&slot<=128?(int)slot-1:null,Source="imported:virtualdj"});
            }
            yield return new(path,track,cues);
        }
    }
    public static IReadOnlyList<VirtualDjList> ReadLists(string directory,ICollection<string>? warnings=null)
    {
        var result=new List<VirtualDjList>();
        foreach(var section in new[]{"MyLists","My Lists","Folders","Playlists","History"})
        {
            var folder=Path.Combine(directory,section);if(!Directory.Exists(folder))continue;
            var options=new EnumerationOptions{RecurseSubdirectories=true,IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint};
            foreach(var file in Directory.EnumerateFiles(folder,"*",options).Order(StringComparer.OrdinalIgnoreCase))
            {
                var extension=Path.GetExtension(file).ToLowerInvariant();if(extension is not (".xml" or ".vdjfolder" or ".m3u" or ".m3u8"))continue;
                try
                {
                var paths=new List<string>();
                if(extension is ".m3u" or ".m3u8")
                {foreach(var line in File.ReadLines(file)){var value=line.Trim();if(value.Length==0||value.StartsWith('#'))continue;var path=ResolvePath(value,Path.GetDirectoryName(file)!);if(path!=null)paths.Add(path);}}
                else
                {
                    using var reader=Open(file);var xml=XDocument.Load(reader);if(xml.Root?.Name.LocalName!="VirtualFolder"){warnings?.Add(Path.GetFileName(file)+": dynamischer Filter oder unbekanntes Listenformat nicht übernommen.");continue;}
                    var ordered=xml.Root.Elements().Where(e=>e.Name.LocalName.Equals("song",StringComparison.OrdinalIgnoreCase)).Select((e,i)=>(Element:e,Index:i,Order:Number(Attr(e,"idx")))).ToArray();
                    if(Attr(xml.Root,"ordered")=="yes")ordered=ordered.OrderBy(e=>e.Order).ThenBy(e=>e.Index).ToArray();
                    foreach(var item in ordered){var path=ResolvePath(Attr(item.Element,"path")??"",Path.GetDirectoryName(file)!);if(path!=null)paths.Add(path);}
                }
                var relative=Path.GetRelativePath(directory,file).Replace('\\','/');var segments=relative.Split('/');
                result.Add(new(relative,Path.GetFileNameWithoutExtension(file),segments[..^1],paths));
                }
                catch(Exception ex) when(ex is XmlException or IOException or UnauthorizedAccessException)
                {warnings?.Add(Path.GetRelativePath(directory,file)+": Liste nicht lesbar, übrige Listen werden weiter importiert. "+ex.Message);}
            }
        }
        return result;
    }
}
