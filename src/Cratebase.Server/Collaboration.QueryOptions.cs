using System.Text.Json;
using Cratebase.Core.Models;
namespace Cratebase.Server;
public sealed partial class Collaboration
{
    private sealed record BrowserQueryOptions(string Sort="default",bool Descending=false,string SearchField="all",MetadataFilter[]? Filters=null);
    private static TrackQuery BrowserQuery(TrackQuery request,string? json)
    {
        if(string.IsNullOrWhiteSpace(json))return request;
        if(json.Length>8192)throw new ArgumentException("Zu viele Filter.");
        BrowserQueryOptions options;
        try{options=JsonSerializer.Deserialize<BrowserQueryOptions>(json,new JsonSerializerOptions(JsonSerializerDefaults.Web))??new();}catch(JsonException){throw new ArgumentException("Ungültige Filter.");}
        if(options.Sort!="default")TrackMetadata.Get(options.Sort);
        if(options.SearchField!="all")TrackMetadata.Get(options.SearchField);
        if(options.Filters?.Length>24)throw new ArgumentException("Maximal 24 Filter.");
        foreach(var filter in options.Filters??[]){if(filter==null||filter.Value==null||filter.Value.Length>256)throw new ArgumentException("Ungültiger Filterwert.");TrackMetadata.Validate(filter);}
        return request with{Sort=options.Sort,Descending=options.Descending,SearchField=options.SearchField,Filters=request.Source.Kind==LibraryTargetKind.ClubCollection?options.Filters?.Where(f=>f.Field!="club").ToArray():options.Filters};
    }
}
