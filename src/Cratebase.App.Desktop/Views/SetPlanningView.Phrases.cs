using System.Text.Json;
using Cratebase.Analysis;
using Cratebase.Core.Models;

namespace Cratebase.App.Desktop.Views;

public sealed partial class SetPlanningView
{
    private readonly Dictionary<long,ElectronicStructure> _structures=[];
    private async Task OpenNextReviewAsync()
    {
        _a.Apply();_b.Apply();await SaveCurrentAsync();
        var tracks=(await _tracks.GetByIdsAsync(_plan.Entries.Select(e=>e.TrackId).ToArray(),Token)).ToDictionary(t=>t.Id);
        var audit=SetTransitionAudit.Inspect(_plan.Entries,tracks);
        var candidates=audit.Transitions.Where(t=>t.NeedsReview).Select(t=>t.Index)
            .Concat(_plan.Entries.Select((e,i)=>(e,i)).Where(x=>x.e.AnalysisNote.Contains("Bitte prüfen",StringComparison.Ordinal)).Select(x=>x.i)).Distinct().Order().ToArray();
        if(candidates.Length==0){_status("Keine technischen oder ausdrücklich unsicheren Analysepunkte gefunden. Musikalisches Vorhören bleibt sinnvoll.");return;}
        var index=candidates.FirstOrDefault(i=>i>_table.SelectedIndex,candidates[0]);
        _table.SelectedIndex=index;await LoadDecksAsync();
        var issues=audit.Transitions.FirstOrDefault(t=>t.Index==index)?.Warnings??[];
        _details.Text=$"Prüfpunkt {index+1}: "+string.Join(" · ",issues.Append(_plan.Entries[index].AnalysisNote).Where(s=>s.Length>0));_status(_details.Text);
    }
    private async Task AnalyzeBrowserSourceAsync()
    {
        var candidates=await ReadPlanningBrowserCandidatesAsync(int.MaxValue,Token);
        var eligible=candidates.Where(t=>!t.Trash&&t.MissingSinceUtc==null&&t.DurationMs>0).DistinctBy(t=>t.Id).ToArray();
        if(eligible.Length<2)throw new InvalidOperationException("Die Quelle benötigt mindestens zwei erreichbare Tracks mit bekannter Dauer ohne Trash-Markierung.");
        await SaveCurrentAsync();_plan=new(){Name="Audio-Set · "+(_browserPane?.Title??"Quelle"),Entries=eligible.Select(SetPlanEntry.For).ToList()};
        RefreshPicker();await SaveCurrentAsync();await LoadRowsAsync();await AnalyzeSetAsync(true);
    }
    private async Task AnalyzeSetAsync(bool reorder)
    {
        if(reorder&&_plan.IsFeedbackRetest)throw new InvalidOperationException("Dieses Set enthält feste Fehlerpaare. Mit ‚Phrasen analysieren‘ prüfen; automatisches Umordnen würde A→B aufbrechen.");
        await ApplyMarkersAsync();
        var tracks=await _tracks.GetByIdsAsync(_plan.Entries.Select(e=>e.TrackId).ToArray(),Token);
        if(tracks.Count<2)throw new InvalidOperationException("Mindestens zwei Tracks ins Set ziehen oder eine Playlist über den Browser hinzufügen.");
        var analyzed=new Dictionary<long,ElectronicStructure>();var count=0;
        foreach(var track in tracks)
        {
            Token.ThrowIfCancellationRequested();_status($"Audio-/Phrasenanalyse {++count}/{tracks.Count}: {track.DisplayTitle}");
            var path=await ResolveAsync(track,Token);var info=new FileInfo(path);
            if(!info.Exists||track.Bpm is not (>0))throw new IOException($"{track.DisplayTitle}: Datei oder BPM fehlen. Bestehender Plan bleibt erhalten.");
            var cues=_cues==null?[]:await _cues.GetForTrackAsync(track.Id,Token);
            var grid=_plan.Entries.First(e=>e.TrackId==track.Id).BeatGridOverrideMs??cues.FirstOrDefault(c=>c.Type=="grid_marker")?.PositionMs;
            var key=$"phrase-v5:{track.Id}:{info.Length}:{info.LastWriteTimeUtc.Ticks}:{track.Bpm}:{grid}:{track.DurationMs}";
            var cached=await _state.ReadAsync(key,Token);
            var structure=cached==null?null:JsonSerializer.Deserialize<ElectronicStructure>(cached);
            if(structure==null)
            {
                var wave=await new FfmpegWaveformGenerator(_ffmpeg(),100000).GenerateAsync(path,Token)??throw new IOException("Keine Audioenergie: "+track.DisplayTitle);
                var ct=Token;structure=await Task.Run(()=>ElectronicPhraseAnalyzer.Analyze(wave,track.DurationMs,track.Bpm!.Value,grid),ct);
                await _cache.SaveAsync(track,wave,Token);
                await _state.WriteAsync(key,JsonSerializer.Serialize(structure),Token);
            }
            analyzed[track.Id]=structure;
        }
        var ordered=reorder?await Task.Run(()=>ElectronicPhraseAnalyzer.Order(tracks,analyzed,Options(),Token),Token):_plan.Entries.Select(e=>tracks.Single(t=>t.Id==e.TrackId)).ToArray();
        if(reorder&&ordered.Count!=tracks.Count)throw new InvalidOperationException("Nicht alle Tracks passen zu BPM-/Genre-Grenzen. Grenzen anpassen oder nur Übergänge analysieren; die Reihenfolge bleibt erhalten.");
        var manualGrids=_plan.Entries.GroupBy(e=>e.TrackId).ToDictionary(g=>g.Key,g=>g.First().BeatGridOverrideMs);
        var notes=_plan.Entries.Select(e=>e.Note).ToArray();
        var notesById=_plan.Entries.GroupBy(e=>e.TrackId).ToDictionary(g=>g.Key,g=>g.First().Note);
        var entries=ordered.Select(t=>new SetPlanEntry {TrackId=t.Id,BeatGridOverrideMs=manualGrids.GetValueOrDefault(t.Id),PlayMs=0,BassTradeMs=Math.Max(0,t.DurationMs-1),FadeOutMs=t.DurationMs,MixInMs=0,PhraseGridMs=analyzed[t.Id].GridMs,PhrasePositionsMs=analyzed[t.Id].Phrases.Select(p=>p.PositionMs).ToArray()}).ToList();
        for(var i=0;i<ordered.Count-1;i++)ElectronicPhraseAnalyzer.PlanPair(ordered[i],ordered[i+1],analyzed[ordered[i].Id],analyzed[ordered[i+1].Id],entries[i],entries[i+1]);
        for(var i=0;i<entries.Count;i++){var note=reorder?notesById.GetValueOrDefault(entries[i].TrackId):i<notes.Length?notes[i]:null;if(!string.IsNullOrEmpty(note))entries[i].Note=note;}
        Token.ThrowIfCancellationRequested();foreach(var pair in analyzed)_structures[pair.Key]=pair.Value;
        _plan.Entries=entries;await SaveCurrentAsync();await LoadRowsAsync();
        _status("Phrasen und Übergänge geplant. 4/4-Raster mit 8/16/32-Takt-Kandidaten; geschätzte Raster und Übergänge bitte vorhören. Traktor-Cues bleiben erhalten.");
    }
}
