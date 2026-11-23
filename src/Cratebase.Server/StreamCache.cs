using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Cratebase.Server;

/// <summary>Compressed derivatives in the private cache; MP3 sources within the bitrate profile pass through unchanged.</summary>
public sealed class StreamCache(string directory)
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string,long> sourceRates=new();
    private readonly SemaphoreSlim _encoder = new(1, 1);
    public static readonly int[] Bitrates = [96, 160, 256, 320];

    public async Task<string> PrepareAsync(string source, int bitrate, ServerSettings settings, CancellationToken ct)
    {
        if (!Bitrates.Contains(bitrate)) throw new ArgumentException("Qualität muss 96, 160, 256 oder 320 kbit/s sein.");
        var info = new FileInfo(source);
        if (!info.Exists) throw new FileNotFoundException("Datei nicht erreichbar.");
        // Avoid a second lossy encode for MP3 sources already within the requested profile.
        if(Path.GetExtension(source).Equals(".mp3",StringComparison.OrdinalIgnoreCase))
        {
            var probe=Path.Combine(Path.GetDirectoryName(settings.FfmpegPath)??"",OperatingSystem.IsWindows()?"ffprobe.exe":"ffprobe");
            if(!File.Exists(probe))probe="ffprobe";
            var identity=$"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
            if(sourceRates.TryGetValue(identity,out var known)){if(known>0&&known<=bitrate*1000L)return source;}
            else try
            {
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(10));
                var psi=new ProcessStartInfo(probe){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
                foreach(var arg in new[]{"-v","error","-show_entries","format=bit_rate","-of","json",source})psi.ArgumentList.Add(arg);
                using var process=Process.Start(psi)??throw new IOException("Audioformat konnte nicht geprüft werden.");
                using var cancel=timeout.Token.Register(()=>{try{if(!process.HasExited)process.Kill(true);}catch(InvalidOperationException){}});
                var output=process.StandardOutput.ReadToEndAsync(timeout.Token);var error=process.StandardError.ReadToEndAsync(timeout.Token);
                await process.WaitForExitAsync(timeout.Token);await error;using var data=JsonDocument.Parse(await output);
                if(process.ExitCode==0&&data.RootElement.TryGetProperty("format",out var format)&&format.TryGetProperty("bit_rate",out var value)&&long.TryParse(value.GetString(),out var rate))
                {if(sourceRates.Count>4096)sourceRates.Clear();sourceRates[identity]=rate;if(rate>0&&rate<=bitrate*1000L)return source;}
            }
            catch(OperationCanceledException) when(!ct.IsCancellationRequested){}
            catch(Exception ex) when(ex is IOException or System.ComponentModel.Win32Exception or JsonException or InvalidOperationException){}

        }
        // A single encoder also makes cleanup/publishing deterministic. Range readers share files for deletion.
        await _encoder.WaitAsync(ct);
        try
        {
            Directory.CreateDirectory(directory);
            var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{bitrate}|mp3-v1")));
            var output = Path.Combine(directory, key + ".mp3");
            if (File.Exists(output)) { File.SetLastWriteTimeUtc(output, DateTime.UtcNow); return output; }
            var limit = settings.CacheMegabytes * 1024L * 1024;
            foreach (var old in new DirectoryInfo(directory).EnumerateFiles("*.part")) { try { old.Delete(); } catch (IOException) { } }
            var part = output + ".part";
            var start = new ProcessStartInfo(settings.FfmpegPath) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
            foreach (var arg in new[] { "-nostdin", "-v", "error", "-y", "-i", source, "-map", "0:a:0", "-vn", "-sn", "-dn", "-map_metadata", "-1", "-ac", "2", "-ar", "44100", "-c:a", "libmp3lame", "-b:a", bitrate + "k", "-fs", (limit+65536).ToString(System.Globalization.CultureInfo.InvariantCulture), "-f", "mp3", part }) start.ArgumentList.Add(arg);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(10));
            using var process = Process.Start(start) ?? throw new IOException("FFmpeg konnte nicht gestartet werden.");
            using var cancel = timeout.Token.Register(() => { try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { } });
            var error = process.StandardError.ReadToEndAsync();
            var stdout = process.StandardOutput.ReadToEndAsync();
            try
            {
                await process.WaitForExitAsync(timeout.Token); await stdout;
                var diagnostic = await error;
                if (process.ExitCode != 0) throw new IOException("Streaming-Encoder fehlgeschlagen. FFmpeg mit libmp3lame erforderlich. " + diagnostic[..Math.Min(diagnostic.Length, 300)]);
                if (new FileInfo(part).Length > limit) throw new IOException("Dieser Track überschreitet den Streaming-Cache. Cache in den Server-Einstellungen vergrößern.");
                var files = new DirectoryInfo(directory).EnumerateFiles("*.mp3").OrderBy(f => f.LastWriteTimeUtc).ToList();
                var size = files.Sum(f => f.Length) + new FileInfo(part).Length;
                foreach (var file in files) { if (size <= limit) break; try { var bytes = file.Length; file.Delete(); size -= bytes; } catch (IOException) { } }
                if (size > limit) throw new IOException("Streaming-Cache ist belegt. Später erneut versuchen.");
                File.Move(part, output); return output;
            }
            finally
            {
                if (!process.HasExited) { process.Kill(true); await process.WaitForExitAsync(CancellationToken.None); }
                if (File.Exists(part)) File.Delete(part);
            }
        }
        finally { _encoder.Release(); }
    }
}
