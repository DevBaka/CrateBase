using System.Diagnostics;
namespace Cratebase.Analysis;
public sealed partial class ListeningDownload(string uv)
{
    public static Uri ValidateUrl(string input)
    {
        if(!Uri.TryCreate(input,UriKind.Absolute,out var uri)||uri.Scheme!="https"||uri.UserInfo.Length>0||input.Length>2048)throw new ArgumentException("Einen vollständigen HTTPS-Link ohne Zugangsdaten eingeben.");
        var host=uri.IdnHost;var allowed=new[]{"youtube.com","youtu.be","soundcloud.com","bandcamp.com"};
        if(!allowed.Any(h=>host==h||host.EndsWith("."+h,StringComparison.OrdinalIgnoreCase)))throw new ArgumentException("Hör-Import unterstützt zunächst YouTube, SoundCloud und Bandcamp.");return uri;
    }
    public async Task<string> DownloadAsync(string input,string directory,string ffmpeg,CancellationToken ct,bool preserveAudio=false)
    {
        var uri=ValidateUrl(input);directory=Path.GetFullPath(directory);Directory.CreateDirectory(directory);
        if(!File.Exists(uv))throw new IOException("Cratebase-Python-Einrichtung fehlt. App über start.bat einrichten.");
        var staging=Path.Combine(directory,".cratebase-download-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(staging);if(OperatingSystem.IsWindows())File.SetAttributes(staging,File.GetAttributes(staging)|FileAttributes.Hidden);
        try
        {
            var baseDirectory=Path.GetDirectoryName(Path.GetDirectoryName(uv))!;
            var info=new ProcessStartInfo(uv){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            info.Environment["UV_PYTHON_INSTALL_DIR"]=Path.Combine(baseDirectory,"managed-python");info.Environment["UV_CACHE_DIR"]=Path.Combine(baseDirectory,"cache");
            foreach(var arg in new[]{"--no-config","tool","run","--python",Path.Combine(baseDirectory,"python","Scripts","python.exe"),"--with","deno","--from","yt-dlp[default]","yt-dlp","--ignore-config","--no-playlist","--no-overwrites","--restrict-filenames","--max-downloads","1","--max-filesize","1G","--match-filter","duration <= 14400 & !is_live","--socket-timeout","15","--retries","2","--fragment-retries","2","--limit-rate","3M","--format","bestaudio/best","--extract-audio","--audio-format",preserveAudio?"best":"mp3","--audio-quality","0","--embed-metadata","--ffmpeg-location",ffmpeg,"--js-runtimes","deno","--output",Path.Combine(staging,"%(title).140B [%(id)s].%(ext)s"),"--print","after_move:CBFILE:%(filepath)s","--",uri.AbsoluteUri})info.ArgumentList.Add(arg);
            using var process=Process.Start(info)??throw new IOException("Download konnte nicht gestartet werden.");
            using var registration=ct.Register(()=>{try{if(!process.HasExited)process.Kill(true);}catch(InvalidOperationException){}});
            var output=process.StandardOutput.ReadToEndAsync(ct);var error=process.StandardError.ReadToEndAsync(ct);await process.WaitForExitAsync(ct);var text=await output;var diagnostic=await error;ct.ThrowIfCancellationRequested();
            var file=text.Split('\n').LastOrDefault(l=>l.StartsWith("CBFILE:",StringComparison.Ordinal))?[7..].Trim();
            if(process.ExitCode is not (0 or 101)||file==null){
                var reason=diagnostic.Split('\n').LastOrDefault(l=>l.Contains("ERROR:",StringComparison.OrdinalIgnoreCase)||l.Contains("does not pass filter",StringComparison.OrdinalIgnoreCase));
                if(reason==null&&process.ExitCode==0)reason="Kein Audio gespeichert. Maximal 4 Stunden / 1 GB pro Video; keine laufenden Livestreams.";
                throw new IOException("Quelle konnte nicht geladen werden: "+(reason?.Trim()??"Python-/JavaScript-Laufzeit oder Quelle nicht verfügbar."));
            }
            file=Path.GetFullPath(file);var extension=Path.GetExtension(file).ToLowerInvariant();if(!file.StartsWith(staging+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||!File.Exists(file)||(preserveAudio?extension is not(".m4a" or ".opus" or ".ogg" or ".mp3" or ".flac" or ".wav"):extension!=".mp3"))throw new IOException("Audio-Download unvollständig oder Format nicht unterstützt.");
            var target=Path.Combine(directory,Path.GetFileName(file));if(File.Exists(target))target=Path.Combine(directory,Path.GetFileNameWithoutExtension(file)+"-"+Guid.NewGuid().ToString("N")[..6]+extension);File.Move(file,target,false);return target;
        }
        finally{foreach(var file in Directory.EnumerateFiles(staging))try{File.Delete(file);}catch(IOException){}try{Directory.Delete(staging,false);}catch(IOException){}}
    }
}
