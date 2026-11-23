using System.Diagnostics;
using System.Globalization;
using System.Text;
using Cratebase.Core.Models;

namespace Cratebase.Analysis;

public sealed class SetVideoRenderer(string ffmpeg,string workDirectory)
{
    public static string Chapters(SetVideoProject p)
    {
        var selected=p.Tracks.Where(t=>t.Include).OrderBy(t=>t.Start).ToArray();
        var tracks=selected.Where(t=>t.Start<p.TrimEnd&&(t.End>t.Start?t.End:selected.FirstOrDefault(next=>next.Start>t.Start)?.Start??p.TrimEnd)>p.TrimStart).ToArray();
        var result=new List<string>();
        if(tracks.Length>0&&tracks[0].Start>p.TrimStart)result.Add("00:00 Beginn");
        foreach(var group in tracks.GroupBy(t=>(long)Math.Floor(Math.Max(0,t.Start-p.TrimStart))).OrderBy(g=>g.Key))
            result.Add(HistoryAudioReport.Timestamp(group.Key)+" "+string.Join(" + ",group.Select(t=>(string.IsNullOrWhiteSpace(t.Artist)?t.Title:t.Artist+" – "+t.Title).Replace('\n',' ').Replace('\r',' ')).Distinct()));
        return string.Join(Environment.NewLine,result);
    }
    private static string N(double n)=>n.ToString("0.###",CultureInfo.InvariantCulture);
    private static string Time(double seconds){var t=TimeSpan.FromSeconds(Math.Max(0,seconds));return $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}.{t.Milliseconds/10:00}";}
    public static string SafeText(string value)=>value.Replace('\\','/').Replace('{','(').Replace('}',')').Replace("\r","").Replace("\n","\\N");
    public static string BuildAss(SetVideoProject p,double windowStart,double windowEnd)
    {
        var font=p.Font.Replace(',',' ').Replace('\r',' ').Replace('\n',' ');
        var text=new StringBuilder("[Script Info]\nScriptType: v4.00+\nPlayResX: 1920\nPlayResY: 1080\nWrapStyle: 0\nScaledBorderAndShadow: yes\n[V4+ Styles]\nFormat: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding\n");
        text.AppendLine($"Style: Base,{font},{p.FontSize},&H00FFFFFF,&H00FFFFFF,&H00101010,&H88000000,0,0,0,0,100,100,0,0,1,2,1,7,40,40,40,1");
        text.AppendLine("[Events]\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text");
        void Event(int layer,double start,double end,string content)
        {
            start=Math.Max(start,Math.Max(p.TrimStart,windowStart));end=Math.Min(end,Math.Min(p.TrimEnd,windowEnd));
            if(end<=start)return;text.AppendLine($"Dialogue: {layer},{Time(start-windowStart)},{Time(end-windowStart)},Base,,0,0,0,,{content}");
        }
        if(p.ShowTracks)
        {
            var selected=p.Tracks.Where(t=>t.Include).OrderBy(t=>t.Start).ToArray();
            var occupied=new List<double>();
            foreach(var track in selected)
            {
                var end=track.End>track.Start?track.End:selected.FirstOrDefault(t=>t.Start>track.Start)?.Start??p.TrimEnd;
                var title=string.IsNullOrWhiteSpace(track.Artist)?track.Title:track.Artist+" – "+track.Title;
                var slot=occupied.FindIndex(t=>t<=track.Start);if(slot<0){slot=occupied.Count;occupied.Add(end);}else occupied[slot]=end;
                var y=Math.Max(30,p.TrackY*10.8-slot*(p.FontSize*1.5));
                Event(1,track.Start,end,$"{{\\an7\\pos({N(p.TrackX*19.2)},{N(y)})\\bord3\\shad2\\fad(180,180)}}"+SafeText(title));
            }
        }
        if(p.Subscribe)
            Event(3,p.TrimStart+p.SubscribeAt,p.TrimStart+p.SubscribeAt+7,$"{{\\an2\\move(960,1160,960,980,0,500)\\fad(400,400)\\fs42\\b1\\bord14\\3c&H2020C8&\\t(500,1000,\\fscx108\\fscy108)\\t(1000,1500,\\fscx100\\fscy100)}}"+SafeText(p.SubscribeText));
        if(p.EndCardSeconds>0)
        {
            var start=Math.Max(p.TrimStart,p.TrimEnd-p.EndCardSeconds);
            Event(4,start,p.TrimEnd,"{\\an7\\pos(80,100)\\p1\\bord0\\1c&H101018&\\alpha&H30&}m 0 0 l 1760 0 1760 800 0 800{\\p0}");
            Event(5,start,p.TrimEnd,"{\\an8\\pos(960,160)\\fs48\\b1\\fad(300,300)}"+SafeText(p.EndCardText));
            Event(5,start,p.TrimEnd,"{\\an7\\pos(250,390)\\p1\\1a&HFF&\\3a&H00&\\3c&HFFFFFF&\\bord3}m 0 0 l 640 0 640 360 0 360 0 0{\\p0}");
            Event(5,start,p.TrimEnd,"{\\an7\\pos(1030,390)\\p1\\1a&HFF&\\3a&H00&\\3c&HFFFFFF&\\bord3}m 0 0 l 640 0 640 360 0 360 0 0{\\p0}");
            Event(5,start,p.TrimEnd,"{\\an5\\pos(570,570)\\fs36\\bord3}Nächstes Set");
            Event(5,start,p.TrimEnd,"{\\an5\\pos(1350,570)\\fs36\\bord3}Mehr Musik");
        }
        foreach(var bubble in p.Bubbles.Where(b=>b.Include&&!string.IsNullOrWhiteSpace(b.Text)))
        {
            var wrapped=Wrap(bubble.Text,32);var height=Math.Max(190,(wrapped.Count(c=>c=='\n')+1)*40+44);
            var x=Math.Clamp(bubble.X,0,65)*19.2;var y=Math.Min(Math.Clamp(bubble.Y,0,72)*10.8,1080-height-55);
            var dark=bubble.Style=="Dunkel";var neon=bubble.Style=="Neon";var thought=bubble.Style=="Gedanke";
            var fill=dark?"202020":neon?"502010":"FFFFFF";var color=dark||neon?"FFFFFF":"151515";
            var shape=thought?"m 30 0 b 0 0 0 30 0 50 l 0 160 b 0 190 30 190 40 190 l 570 190 b 610 190 610 160 610 150 l 610 40 b 610 0 580 0 570 0 l 30 0 m 100 205 l 115 205 115 220 100 220 m 80 230 l 90 230 90 240 80 240":"m 20 0 l 590 0 b 610 0 610 20 610 20 l 610 170 b 610 190 590 190 590 190 l 130 190 80 240 95 190 20 190 b 0 190 0 170 0 170 l 0 20 b 0 0 20 0 20 0";
            Event(6,bubble.Start,bubble.End,$"{{\\an7\\pos({N(x)},{N(y)})\\p1\\fscy{N(height/190.0*100)}\\1c&H{fill}&\\3c&H{(neon?"FFCC22":"101010")}&\\bord{(neon?5:2)}\\fad(200,200)}}{shape}{{\\p0}}");
            Event(7,bubble.Start,bubble.End,$"{{\\an7\\pos({N(x+26)},{N(y+22)})\\fs32\\1c&H{color}&\\bord0\\shad0\\fad(200,200)}}"+SafeText(wrapped));
        }
        return text.ToString();
    }
    private static string Wrap(string value,int width)
    {
        var lines=new List<string>();var line="";foreach(var word in value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries).SelectMany(w=>w.Length>width?w.Chunk(width).Select(c=>new string(c)):new[]{w})){if(line.Length+word.Length>width&&line.Length>0){lines.Add(line);line="";}line+=(line.Length>0?" ":"")+word;}if(line.Length>0)lines.Add(line);return string.Join("\n",lines);
    }
    public static void Validate(SetVideoProject p,double sourceDuration)
    {
        if(!new[]{p.TrimStart,p.TrimEnd,p.FadeIn,p.FadeOut,p.CleanAudioOffset,p.TrackX,p.TrackY,p.EndCardSeconds,p.SubscribeAt}.All(double.IsFinite)||p.TrimStart<0||p.TrimEnd<=p.TrimStart||p.TrimEnd>sourceDuration+.1)throw new ArgumentException("Schnittbereich muss innerhalb der Aufnahme liegen.");
        var duration=p.TrimEnd-p.TrimStart;if(p.FadeIn<0||p.FadeOut<0||p.FadeIn+p.FadeOut>duration||p.EndCardSeconds<0||p.EndCardSeconds>duration||p.FontSize is <12 or >100||p.SubscribeAt<0||p.TrackX is <0 or >90||p.TrackY is <0 or >95)throw new ArgumentException("Fades, Endcard, Position oder Schriftgröße passen nicht zum Export.");
        foreach(var b in p.Bubbles)if(!double.IsFinite(b.Start)||!double.IsFinite(b.End)||!double.IsFinite(b.X)||!double.IsFinite(b.Y)||b.Start<0||b.End<=b.Start||b.Text.Length>220)throw new ArgumentException("Sprechblasen benötigen gültige Zeiten und höchstens 220 Zeichen.");
        foreach(var t in p.Tracks)if(!double.IsFinite(t.Start)||!double.IsFinite(t.End)||t.Start<0||t.End<0||t.End>0&&t.End<=t.Start)throw new ArgumentException("Trackanzeige: ungültige Start-/Endzeit.");
    }
    public async Task RenderAsync(SetVideoProject p,string destination,IProgress<string>? progress,CancellationToken ct,double? previewAt=null)
    {
        var duration=await new SetVideoFrames(ffmpeg).DurationAsync(p.Video,ct);Validate(p,duration);
        destination=Path.GetFullPath(destination);
        if(Path.GetExtension(destination).ToLowerInvariant()!=".mp4"||new[]{p.Video,p.CleanAudio}.Any(s=>!string.IsNullOrWhiteSpace(s)&&Path.GetFullPath(s).Equals(destination,StringComparison.OrdinalIgnoreCase)))throw new ArgumentException("Export als neue MP4-Datei speichern; Quelldateien bleiben unverändert.");
        var start=previewAt.HasValue?Math.Clamp(previewAt.Value,p.TrimStart,p.TrimEnd-.01):p.TrimStart;var end=previewAt.HasValue?Math.Min(p.TrimEnd,start+12):p.TrimEnd;
        if(!string.IsNullOrWhiteSpace(p.CleanAudio))
        {
            var cleanDuration=await new SetVideoFrames(ffmpeg).DurationAsync(p.CleanAudio,ct);
            if(start+p.CleanAudioOffset<0||end+p.CleanAudioOffset>cleanDuration+.1)throw new ArgumentException("Die gewählte Musikspur deckt den Schnittbereich mit diesem Versatz nicht ab.");
        }
        var dir=Path.Combine(workDirectory,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        var ass=Path.Combine(dir,"overlays.ass");
        var temp=destination+"."+Guid.NewGuid().ToString("N")+".partial.mp4";
        try
        {
            await File.WriteAllTextAsync(ass,BuildAss(p,start,end),new UTF8Encoding(false),ct);
            var filters="scale=1920:1080:force_original_aspect_ratio=decrease,pad=1920:1080:(ow-iw)/2:(oh-ih)/2,setsar=1,subtitles=overlays.ass";
            if(p.FadeIn>0&&start<p.TrimStart+p.FadeIn)filters+=$",fade=t=in:st=0:d={N(Math.Min(p.FadeIn,end-start))}";
            if(p.FadeOut>0&&end>p.TrimEnd-p.FadeOut)filters+=$",fade=t=out:st={N(Math.Max(0,p.TrimEnd-p.FadeOut-start))}:d={N(p.FadeOut)}";
            var args=new List<string>{"-nostdin","-v","error","-n","-ss",N(start),"-i",Path.GetFullPath(p.Video)};
            var audioIndex=0;
            if(!string.IsNullOrWhiteSpace(p.CleanAudio)){args.AddRange(["-ss",N(start+p.CleanAudioOffset),"-i",Path.GetFullPath(p.CleanAudio)]);audioIndex=1;}
            var audio="asetpts=PTS-STARTPTS";
            if(p.FadeAudio){if(p.FadeIn>0&&start<p.TrimStart+p.FadeIn)audio+=$",afade=t=in:st=0:d={N(p.FadeIn)}";if(p.FadeOut>0&&end>p.TrimEnd-p.FadeOut)audio+=$",afade=t=out:st={N(Math.Max(0,p.TrimEnd-p.FadeOut-start))}:d={N(p.FadeOut)}";}
            args.AddRange(["-map","0:v:0","-map",$"{audioIndex}:a:0","-vf",filters,"-af",audio,"-t",N(end-start),"-c:v","libx264","-preset","fast","-crf","20","-pix_fmt","yuv420p","-c:a","aac","-b:a","320k","-movflags","+faststart","-progress","pipe:1","-nostats",temp]);
            await RunAsync(args,dir,end-start,progress,ct);ct.ThrowIfCancellationRequested();File.Move(temp,destination,true);
        }
        finally{if(File.Exists(temp))File.Delete(temp);if(File.Exists(ass))File.Delete(ass);try{Directory.Delete(dir);}catch(IOException){}}
    }
    private async Task RunAsync(IEnumerable<string> args,string dir,double duration,IProgress<string>? progress,CancellationToken ct)
    {
        var start=new ProcessStartInfo(ffmpeg){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true,WorkingDirectory=dir};foreach(var arg in args)start.ArgumentList.Add(arg);
        using var process=Process.Start(start)??throw new IOException("Videoexport konnte nicht starten.");
        using var cancel=ct.Register(()=>{try{if(!process.HasExited)process.Kill(true);}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}});
        var errors=process.StandardError.ReadToEndAsync(ct);
        try
        {
            while(await process.StandardOutput.ReadLineAsync(ct) is {} line)
                if(line.StartsWith("out_time_us=",StringComparison.Ordinal)&&long.TryParse(line.AsSpan(12),out var micros))progress?.Report($"Video wird gerendert: {Math.Clamp(micros/1_000_000.0/duration*100,0,100):0}%");
            await process.WaitForExitAsync(ct);var error=await errors;ct.ThrowIfCancellationRequested();if(process.ExitCode!=0)throw new IOException("Videoexport: "+error[^Math.Min(1800,error.Length)..]);
        }
        finally{if(!process.HasExited){process.Kill(true);await process.WaitForExitAsync(CancellationToken.None);}}
    }
}
