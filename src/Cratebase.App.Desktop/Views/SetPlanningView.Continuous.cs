using Avalonia.Threading;
using Cratebase.Analysis;
using Cratebase.Core.Models;
namespace Cratebase.App.Desktop.Views;
public sealed partial class SetPlanningView
{
    private async Task PreviewContinuousSetAsync()
    {
        await ApplyMarkersAsync();
        if(_plan.Entries.Count>1&&_plan.Entries.Take(_plan.Entries.Count-1).All(e=>e.PlayMs==0&&e.FadeOutMs>120000))
        {_status("Noch keine Übergänge geplant · Phrasen werden zuerst analysiert …");await AnalyzeSetAsync(false);}
        var byId=(await _tracks.GetByIdsAsync(_plan.Entries.Select(e=>e.TrackId).ToArray(),Token)).ToDictionary(t=>t.Id);
        if(_plan.Entries.Any(e=>!byId.ContainsKey(e.TrackId)))throw new InvalidOperationException("Ein Track wurde aus der Collection entfernt.");
        var tracks=_plan.Entries.Select(e=>byId[e.TrackId]).ToArray();var paths=new List<string>();foreach(var track in tracks)paths.Add(await ResolveAsync(track,Token));
        StopPreview();var destination=Path.Combine(_directory,"continuous-set-preview.flac");
        await new ContinuousSetRenderer(_ffmpeg()).RenderAsync(tracks,_plan.Entries,paths,destination,new Progress<string>(_status),Token);
        Token.ThrowIfCancellationRequested();_pauseLibrary();var player=_preview=_audioFactory();player.Volume=.8f;player.Load(destination);
        player.PositionChanged+=(_,_)=>Dispatcher.UIThread.Post(()=>{if(ReferenceEquals(_preview,player))_details.Text=$"Durchgehende Set-Vorschau · festes Zieltempo {tracks[0].Bpm:0.##} BPM · {player.Position:hh\\:mm\\:ss} / {player.Duration:hh\\:mm\\:ss} · kein Live-Mixer";});
        player.PlaybackEnded+=(_,_)=>Dispatcher.UIThread.Post(()=>{if(ReferenceEquals(_preview,player))StopPreview();});player.Play();_status("Durchgehende Set-Vorschau mit geplanten Basswechseln · festes Tempo des ersten Tracks. Originale bleiben unverändert.");
    }
}
