using Cratebase.Core.Models;
using Cratebase.Server;
namespace Cratebase.App.Desktop.Views;
public sealed partial class SetPlanningView
{
    private async Task CreateFeedbackRetestsAsync(){
        var reports=await new TransitionFeedbackStore(TransitionFeedbackStore.DefaultDirectory).ReadAsync(Token);
        var unresolved=reports.GroupBy(r=>(r.Transition.TrackA,r.Transition.TrackB)).Where(g=>g.Any(r=>!r.Good)).Select(g=>g.MaxBy(r=>r.ReportedUtc)!).Where(r=>_includeResolvedFeedback.IsChecked==true||!r.Good).OrderByDescending(r=>r.ReportedUtc).Take(20).ToArray();
        if(unresolved.Length==0)throw new InvalidOperationException("Keine offenen Übergangsfehler gemeldet. Im Player mit ‚Übergang fehlgeschlagen‘ ein Paar festhalten.");
        var tracks=(await _tracks.GetByIdsAsync(unresolved.SelectMany(r=>new[]{r.Transition.TrackA,r.Transition.TrackB}).Distinct().ToArray(),Token)).ToDictionary(t=>t.Id);
        var pairs=unresolved.Where(r=>tracks.ContainsKey(r.Transition.TrackA)&&tracks.ContainsKey(r.Transition.TrackB)).Select(r=>new TransitionRetestPair(r.Id,tracks[r.Transition.TrackA],tracks[r.Transition.TrackB],r.Category)).ToArray();
        var pool=await _candidates(2000,Token);var options=Options();var sets=await Task.Run(()=>TransitionRetestPlanner.Build(pairs,pool,options,Token),Token);
        if(sets.Length==0)throw new InvalidOperationException("Die gemeldeten Trackpaare sind nicht vollständig erreichbar oder spielbar. Die Berichte bleiben erhalten.");
        await SaveCurrentAsync();var created=new List<SetPlan>();
        for(var i=0;i<sets.Length;i++){
            var set=sets[i];var plan=new SetPlan{Name=$"Übergangs-Nachtests {DateTime.Now:MM-dd HH:mm} · {i+1}",IsFeedbackRetest=true,Entries=set.Tracks.Select(SetPlanEntry.For).ToList()};
            foreach(var entry in plan.Entries)entry.Note="Ungeprüfter Nachtest; Übergang analysieren und vorhören.";
            foreach(var test in set.Tests)plan.Entries[test.Index].Note+=$" Festes Fehlerpaar → {set.Tracks[test.Index+1].DisplayTitle} · {test.Reason} · Bericht {test.FeedbackId:N}.";
            _plan=plan;RefreshPicker();await SaveCurrentAsync();created.Add(plan);
        }
        _plan=created[0];RefreshPicker();await LoadRowsAsync();
        _status($"{created.Count} Nachtest-Sets · {sets.Sum(s=>s.Tests.Length)}/{unresolved.Length} Fehlerpaare. Reihenfolge A→B bleibt erhalten; Verbindungen sind Metadatenvorschläge, noch keine bestätigten Audiomixe. Nicht verbindbare Gruppen liegen in getrennten Sets.");
    }
}
