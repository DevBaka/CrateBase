using System.Diagnostics;
using System.Text.Json;
namespace Cratebase.Analysis;

public sealed record MusicDiscoveryRequest(string Query="",string Mode="genre",int? Year=null,bool IncludeMusicVideos=false,string[]? Exclude=null)
{
    public MusicDiscoveryRequest Validate()
    {
        var q=(Query??"").Trim();
        if(q.Length is <2 or >300||q.Any(char.IsControl))throw new ArgumentException("Genre, Künstler oder öffentliche YouTube-Music-Playlist eingeben (2–300 Zeichen).");
        if(Mode is not("genre" or "releases" or "playlist" or "recommendations" or "radio"))throw new ArgumentException("Unbekannter Entdecken-Modus.");
        if(Mode=="releases"&&(Year is null||Year<1900||Year>DateTime.UtcNow.Year+1))throw new ArgumentException("Gültiges Veröffentlichungsjahr wählen.");
        if(Mode is "playlist" or "recommendations")
        {
            var uri=ListeningDownload.ValidateUrl(q);
            if(uri.IdnHost is not("youtube.com" or "www.youtube.com" or "music.youtube.com"))throw new ArgumentException("Eine öffentliche YouTube- oder YouTube-Music-Playlist verwenden.");
            q=uri.Query.TrimStart('?').Split('&').Select(p=>p.Split('=',2)).Where(p=>p.Length==2&&p[0]=="list").Select(p=>Uri.UnescapeDataString(p[1])).FirstOrDefault()??"";
            if(q.Length is <8 or >150||!q.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_'))throw new ArgumentException("Im Link fehlt eine gültige Playlist-ID (list=…).");
        }
        if(Mode=="radio"&&!MusicDiscovery.IsVideoId(q))throw new ArgumentException("Ungültiger Radio-Ausgangspunkt.");
        return this with{Query=q,Exclude=(Exclude??[]).Where(MusicDiscovery.IsVideoId).Distinct().TakeLast(1000).ToArray()};
    }
}
public sealed record MusicDiscoveryTrack(string VideoId,string Title,string Artist,string Album,int DurationSeconds,int? ReleaseYear,bool MusicVideo,string Reason)
{
    public string Url=>"https://music.youtube.com/watch?v="+VideoId;
    public string DateLabel=>ReleaseYear is {} year?"Veröffentlichungsjahr: "+year:"Veröffentlichung unbekannt";
}
public sealed record MusicDiscoveryResult(MusicDiscoveryTrack[] Tracks,string Note);

/// <summary>Unauthenticated catalog metadata; media loading remains in ListeningDownload.</summary>
public sealed class MusicDiscovery(string uv)
{
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    public static bool IsVideoId(string? value)=>value?.Length==11&&value.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_');
    public static MusicDiscoveryResult Parse(string input)
    {
        using var doc=JsonDocument.Parse(input,new JsonDocumentOptions{MaxDepth=20});
        if(doc.RootElement.TryGetProperty("error",out var error))throw new IOException(error.GetString());
        var result=JsonSerializer.Deserialize<MusicDiscoveryResult>(input,Json)??throw new IOException("Keine Musikdaten empfangen.");
        return new((result.Tracks??[]).Where(t=>IsVideoId(t.VideoId)&&!string.IsNullOrWhiteSpace(t.Title)&&!string.IsNullOrWhiteSpace(t.Artist)&&t.DurationSeconds is >=45 and <=1800)
            .DistinctBy(t=>t.VideoId).DistinctBy(t=>(t.Artist.Trim().ToUpperInvariant(),t.Title.Trim().ToUpperInvariant())).Take(40).ToArray(),result.Note??"");
    }
    public async Task<MusicDiscoveryResult> FindAsync(MusicDiscoveryRequest request,CancellationToken ct)
    {
        request=request.Validate();
        if(!File.Exists(uv))throw new IOException("Die verwaltete Python-Laufzeit fehlt. Cratebase über start.bat einrichten.");
        var home=Path.GetDirectoryName(Path.GetDirectoryName(uv))!;
        var info=new ProcessStartInfo(uv){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
        info.Environment["UV_PYTHON_INSTALL_DIR"]=Path.Combine(home,"managed-python");info.Environment["UV_CACHE_DIR"]=Path.Combine(home,"cache");info.Environment["PYTHONIOENCODING"]="utf-8";
        using var scriptStream=typeof(MusicDiscovery).Assembly.GetManifestResourceStream("Cratebase.Analysis.Scripts.music_discovery.py")!;
        using var scriptReader=new StreamReader(scriptStream);var script=await scriptReader.ReadToEndAsync(ct);
        foreach(var arg in new[]{"--no-config","run","--python",Path.Combine(home,"python","Scripts","python.exe"),"--with","ytmusicapi==1.12.4","python","-c",script})info.ArgumentList.Add(arg);
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(110));
        using var process=Process.Start(info)??throw new IOException("Musiksuche konnte nicht gestartet werden.");
        using var registration=timeout.Token.Register(()=>{try{if(!process.HasExited)process.Kill(true);}catch(InvalidOperationException){}});
        var output=ReadBoundedAsync(process.StandardOutput,2_000_000,timeout.Token);var errors=ReadBoundedAsync(process.StandardError,100_000,timeout.Token);
        await process.StandardInput.WriteAsync(JsonSerializer.Serialize(request,Json).AsMemory(),timeout.Token);process.StandardInput.Close();
        try{await process.WaitForExitAsync(timeout.Token);var text=await output;await errors;if(string.IsNullOrWhiteSpace(text))throw new IOException("YouTube Music konnte nicht abgefragt werden. Netzwerk oder verwaltete Python-Einrichtung prüfen.");return Parse(text);}
        catch(OperationCanceledException) when(!ct.IsCancellationRequested){throw new IOException("YouTube-Music-Abfrage hat zu lange gedauert. Bitte später erneut versuchen.");}
    }
    private static async Task<string> ReadBoundedAsync(StreamReader reader,int maximum,CancellationToken ct)
    {
        var result=new System.Text.StringBuilder();var buffer=new char[4096];int read;
        while((read=await reader.ReadAsync(buffer,ct))>0){if(result.Length+read>maximum)throw new IOException("Musikantwort überschreitet das Größenlimit.");result.Append(buffer,0,read);}
        return result.ToString();
    }
}
