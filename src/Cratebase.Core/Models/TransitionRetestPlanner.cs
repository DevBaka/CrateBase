namespace Cratebase.Core.Models;
public sealed record TransitionRetestPair(Guid FeedbackId,Track A,Track B,string Reason);
public sealed record TransitionRetestEdge(int Index,Guid FeedbackId,string Reason);
public sealed record TransitionRetestSet(Track[] Tracks,TransitionRetestEdge[] Tests);
/// <summary>Keep directed failed pairs intact; connect only across allowed metadata edges.</summary>
public static class TransitionRetestPlanner
{
    public static TransitionRetestSet[] Build(IReadOnlyList<TransitionRetestPair> pairs,IReadOnlyList<Track> pool,SetPlanningOptions options,CancellationToken ct=default){
        bool Eligible(Track t)=>!t.Trash&&t.MissingSinceUtc==null&&t.DurationMs>0;
        var remaining=pairs.Where(p=>p.A.Id!=p.B.Id&&Eligible(p.A)&&Eligible(p.B)).DistinctBy(p=>(p.A.Id,p.B.Id)).ToList();
        var pairIds=remaining.SelectMany(p=>new[]{p.A.Id,p.B.Id}).ToHashSet();
        var bridges=pool.Where(t=>Eligible(t)&&!pairIds.Contains(t.Id)).DistinctBy(t=>t.Id).ToArray();
        var result=new List<TransitionRetestSet>();
        while(remaining.Count>0){
            ct.ThrowIfCancellationRequested();var first=remaining[0];remaining.RemoveAt(0);var tracks=new List<Track>{first.A,first.B};var tests=new List<TransitionRetestEdge>{new(0,first.FeedbackId,first.Reason)};
            while(remaining.Count>0){
                ct.ThrowIfCancellationRequested();var last=tracks[^1];var used=tracks.Select(t=>t.Id).ToHashSet();
                (TransitionRetestPair Pair,Track[] Path,double Cost)? best=null;
                foreach(var pair in remaining){
                    ct.ThrowIfCancellationRequested();var candidates=new List<(Track[] Path,double Cost)>();
                    double Cost(Track a,Track b){if(a.Id==b.Id)return 0;var fit=ClubSetPlanner.Assess(a,b,options);return fit.Allowed?fit.Cost:double.PositiveInfinity;}
                    var direct=Cost(last,pair.A);if(double.IsFinite(direct))candidates.Add(([],direct));
                    var firstHops=bridges.Where(t=>!used.Contains(t.Id)).Select(t=>(Track:t,Cost:Cost(last,t))).Where(t=>double.IsFinite(t.Cost)).OrderBy(t=>t.Cost).Take(12).ToArray();
                    foreach(var hop in firstHops){
                        var end=Cost(hop.Track,pair.A);if(double.IsFinite(end))candidates.Add(([hop.Track],hop.Cost+end+8));
                        // Beam of twelve first hops; at most two bridge tracks.
                        var second=bridges.Where(t=>t.Id!=hop.Track.Id&&!used.Contains(t.Id)).Select(t=>(Track:t,C1:Cost(hop.Track,t),C2:Cost(t,pair.A))).Where(t=>double.IsFinite(t.C1)&&double.IsFinite(t.C2)).OrderBy(t=>t.C1+t.C2).FirstOrDefault();
                        if(second.Track!=null)candidates.Add(([hop.Track,second.Track],hop.Cost+second.C1+second.C2+16));
                    }
                    var chosen=candidates.OrderBy(c=>c.Cost).FirstOrDefault();if(candidates.Count>0&&(best==null||chosen.Cost<best.Value.Cost))best=(pair,chosen.Path,chosen.Cost);
                }
                if(best==null)break;var next=best.Value;tracks.AddRange(next.Path);if(tracks[^1].Id!=next.Pair.A.Id)tracks.Add(next.Pair.A);tests.Add(new(tracks.Count-1,next.Pair.FeedbackId,next.Pair.Reason));tracks.Add(next.Pair.B);remaining.Remove(next.Pair);
            }
            result.Add(new(tracks.ToArray(),tests.ToArray()));
        }
        return result.ToArray();
    }
}
