using System.Diagnostics;
using System.Text.Json;
namespace Cratebase.Analysis;
public sealed record ListeningDownloadSelection(string Title,string[] Urls);
public sealed partial class ListeningDownload
{
    public static ListeningDownloadSelection ParseSelection(string json,int limit)
    {
        if(limit is <1 or >200)throw new ArgumentException("1–200 Playlist-Titel wählen.");
        using var data=JsonDocument.Parse(json);var root=data.RootElement;
        string? Text(JsonElement element,string key)=>element.TryGetProperty(key,out var value)&&value.ValueKind==JsonValueKind.String?value.GetString():null;
        var urls=new List<string>();
        var entries=root.TryGetProperty("entries",out var list)&&list.ValueKind==JsonValueKind.Array?list.EnumerateArray().ToArray():new[]{root};
        foreach(var entry in entries.Take(limit))
        {
            if(entry.ValueKind!=JsonValueKind.Object)continue;
            var raw=Text(entry,"webpage_url")??Text(entry,"url");
            if(raw==null&&Text(entry,"ie_key")=="Youtube"&&Text(entry,"id") is {} id&&id.Length==11&&id.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_'))raw="https://www.youtube.com/watch?v="+id;
            if(raw==null)continue;
            try{var uri=ValidateUrl(raw);if(!urls.Contains(uri.AbsoluteUri,StringComparer.Ordinal))urls.Add(uri.AbsoluteUri);}catch(ArgumentException){}
        }
        if(urls.Count==0)throw new IOException("Keine öffentlich erreichbaren Playlist-Titel gefunden.");
        var title=Text(root,"title")??"Link-Playlist";
        return new(title[..Math.Min(title.Length,150)],urls.ToArray());
    }
    public async Task<ListeningDownloadSelection> ResolvePlaylistAsync(string input,int limit,CancellationToken ct)
    {
        var uri=ValidateUrl(input);if(limit is <1 or >200)throw new ArgumentException("1–200 Playlist-Titel wählen.");
        if(!File.Exists(uv))throw new IOException("Cratebase-Python-Einrichtung fehlt. App über start.bat einrichten.");
        var baseDirectory=Path.GetDirectoryName(Path.GetDirectoryName(uv))!;
        var info=new ProcessStartInfo(uv){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        info.Environment["UV_PYTHON_INSTALL_DIR"]=Path.Combine(baseDirectory,"managed-python");info.Environment["UV_CACHE_DIR"]=Path.Combine(baseDirectory,"cache");
        foreach(var arg in new[]{"--no-config","tool","run","--python",Path.Combine(baseDirectory,"python","Scripts","python.exe"),"--with","deno","--from","yt-dlp[default]","yt-dlp","--ignore-config","--yes-playlist","--flat-playlist","--dump-single-json","--ignore-errors","--playlist-end",limit.ToString(System.Globalization.CultureInfo.InvariantCulture),"--js-runtimes","deno","--",uri.AbsoluteUri})info.ArgumentList.Add(arg);
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromMinutes(3));
        using var process=Process.Start(info)??throw new IOException("Playlist-Abfrage konnte nicht gestartet werden.");
        using var cancellation=timeout.Token.Register(()=>{try{if(!process.HasExited)process.Kill(true);}catch(InvalidOperationException){}});
        var output=process.StandardOutput.ReadToEndAsync(timeout.Token);var error=process.StandardError.ReadToEndAsync(timeout.Token);
        await process.WaitForExitAsync(timeout.Token);var json=await output;var diagnostic=await error;
        if(process.ExitCode!=0||string.IsNullOrWhiteSpace(json))throw new IOException("Playlist konnte nicht gelesen werden: "+diagnostic.Trim()[..Math.Min(diagnostic.Trim().Length,400)]);
        return ParseSelection(json,limit);
    }
}
