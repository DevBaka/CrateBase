using System.Diagnostics;
using System.Globalization;
using Cratebase.Analysis;
using Cratebase.Core.Models;
namespace Cratebase.Server;
public sealed record RoomMixMarkers(double StartMs,double TradeMs,double EndMs,double IncomingMs,double? GridAMs=null,double? GridBMs=null);
public sealed record RoomMixInfo(string Key,long NextTrackId,RoomMixMarkers Markers,double Tempo,string Style,string Note,long TrackId=0,double GridAMs=0,double GridBMs=0,double BpmA=0,double BpmB=0,int OverlapBars=0,double Confidence=0,string[]? Warnings=null,VocalActivity[]? VocalsA=null,VocalActivity[]? VocalsB=null,bool RequiresReview=false,bool BeatSyncVerified=false,double[]? KickReturnsA=null,double[]? KickReturnsB=null,double? PairOffsetMs=null,double? PairDriftMs=null,double? PairCorrelation=null,double? TimingCorrectionMs=null,string? PairMethod=null,StemSection[]? SectionsA=null,StemSection[]? SectionsB=null,bool ContinuityFallback=false,TempoAnchor[]? TimingAnchors=null,double? RenderedAdvanceMs=null);
internal sealed record RoomMixResult(RoomMixInfo Info,string File,float[][] WaveA,float[][] WaveB,long DurationA,long DurationB,WaveformData? DetailA=null,WaveformData? DetailB=null,Func<CancellationToken,Task<RoomMixResult>>? Preview=null);
internal sealed record RoomBeatAnchor(long TrackId,double GridMs,double Bpm);
internal static partial class RoomMixRenderer
{
    internal static readonly SemaphoreSlim Gate=new(1,1);
    internal static RoomMixMarkers Validate(RoomMixMarkers m,Track a,Track b,double tempo)
    {
        if(new[]{m.StartMs,m.TradeMs,m.EndMs,m.IncomingMs}.Any(n=>!double.IsFinite(n))||m.GridAMs is {} ga&&(!double.IsFinite(ga)||ga<0||ga>=a.DurationMs)||m.GridBMs is {} gb&&(!double.IsFinite(gb)||gb<0||gb>=b.DurationMs)||m.StartMs<0||m.TradeMs<m.StartMs||m.EndMs<m.TradeMs||m.EndMs>a.DurationMs||m.EndMs-m.StartMs<500||m.IncomingMs<0||m.IncomingMs+(m.EndMs-m.StartMs)*tempo>b.DurationMs)
            throw new ArgumentException("Übergangsmarker liegen außerhalb der Tracks (ungültige Überlappung).");
        return m;
    }
    internal static async Task<RoomMixResult> Prepare(string key,string directory,string fileA,string fileB,Track a,Track b,string style,RoomMixMarkers? manual,string ffmpeg,CancellationToken ct,double earliestStartMs=0,IReadOnlySet<string>? pinnedKeys=null,bool stemAnalysis=false,bool allowStemBeatSync=false,RoomBeatAnchor? inheritedAnchor=null,int requestedBars=0,bool deferRejectedRender=false)
    {
        if(a.Bpm is not >40||b.Bpm is not >40||a.DurationMs<20000||b.DurationMs<20000)throw new ArgumentException("Automix benötigt BPM und Tracks mit mindestens 20 Sekunden Länge.");
        var tempo=a.Bpm.GetValueOrDefault()/b.Bpm.GetValueOrDefault();if(tempo is <.94 or >1.06)throw new ArgumentException("BPM-Anpassung über 6 %: normale Wiedergabe als Rückfall.");
        await Gate.WaitAsync(ct);
        string? tempoInput=null;string? vocalInput=null;
        try
        {
            Directory.CreateDirectory(directory);
            EvictOldMixes(directory,pinnedKeys??new HashSet<string>{key});
            if(!File.Exists(Path.Combine(directory,key+".flac"))&&new DirectoryInfo(directory).EnumerateFiles("*.flac").Sum(f=>f.Length)>1024L*1024*1024)throw new IOException("Automix-Cache ist durch aktive/frische Übergänge belegt (1 GB). Normale Wiedergabe bleibt aktiv.");
            var generator=new FfmpegWaveformGenerator(ffmpeg,100000);
            var waveCache=new FileWaveformCache(Path.Combine(directory,"analysis-rgb-v1"));
            async Task<WaveformData> Wave(Track track,string path)
            {
                var file=new FileInfo(path);var fingerprint=new Track{Id=track.Id,LibraryRootId=track.LibraryRootId,RelativePath=Path.GetFullPath(path),FileSizeBytes=file.Length,FileModifiedAtUtc=file.LastWriteTimeUtc};
                var data=await waveCache.TryLoadAsync(fingerprint,ct);
                if(data!=null&&data.DurationMs>0&&data.Columns.Count>=Math.Min(100000,data.DurationMs/8))return data;
                data=await generator.GenerateAsync(path,ct)??throw new IOException("Audioanalyse liefert keine Waveform.");
                await waveCache.SaveAsync(fingerprint,data,ct);return data;
            }
            var wa=await Wave(a,fileA);var wb=await Wave(b,fileB);
            Track Timed(Track source,WaveformData wave){var copy=CollabTrack.From(source).ToLocal();copy.Id=source.Id;copy.LibraryRootId=source.LibraryRootId;copy.RelativePath=source.RelativePath;copy.DurationMs=checked((int)(wave.DurationMs>0?wave.DurationMs:source.DurationMs));copy.MissingSinceUtc=source.MissingSinceUtc;return copy;}
            a=Timed(a,wa);b=Timed(b,wb);
            var sa=ElectronicPhraseAnalyzer.Analyze(wa,a.DurationMs,a.Bpm.GetValueOrDefault(),manual?.GridAMs is {} gridA?(long)gridA:null);
            var sb=ElectronicPhraseAnalyzer.Analyze(wb,b.DurationMs,b.Bpm.GetValueOrDefault(),manual?.GridBMs is {} gridB?(long)gridB:null);
            TrackRhythm? rhythmA=null,rhythmB=null;
            if(manual==null&&allowStemBeatSync)
            {
                var data=Environment.GetEnvironmentVariable("CRATEBASE_DATA_DIR")??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase");var rhythm=new TrackRhythmProbe(data,ffmpeg);
                if(rhythm.Available)
                {
                    using var budget=CancellationTokenSource.CreateLinkedTokenSource(ct);budget.CancelAfter(TimeSpan.FromSeconds(45));
                    try
                    {
                        rhythmA=await rhythm.AnalyzeAsync(fileA,budget.Token);rhythmB=await rhythm.AnalyzeAsync(fileB,budget.Token);
                        var ga=rhythmA.Fit(Math.Max(0,a.DurationMs-120000),a.DurationMs,a.Bpm.GetValueOrDefault());var gb=rhythmB.Fit(0,Math.Min(b.DurationMs,120000),b.Bpm.GetValueOrDefault());
                        if(ga.Reliable)sa=ElectronicPhraseAnalyzer.Analyze(wa,a.DurationMs,ga.Bpm,(long)Math.Round(ga.GridMs)) with{Bpm=ga.Bpm,Confidence=Math.Min(.9,ga.BarConfidence)};
                        if(gb.Reliable)sb=ElectronicPhraseAnalyzer.Analyze(wb,b.DurationMs,gb.Bpm,(long)Math.Round(gb.GridMs)) with{Bpm=gb.Bpm,Confidence=Math.Min(.9,gb.BarConfidence)};
                    }
                    catch(OperationCanceledException) when(!ct.IsCancellationRequested){}
                    catch(IOException){}
                }
            }
            var inherited=manual==null&&inheritedAnchor?.TrackId==a.Id?inheritedAnchor:null;
            static long RefineEpoch(ElectronicStructure structure,LocalBeatEstimate fit)
            {var beat=60000/fit.Bpm;var delta=fit.PhaseMs-structure.GridMs;delta-=Math.Round(delta/beat)*beat;var bar=beat*4;return (long)Math.Round(((structure.GridMs+delta)%bar+bar)%bar);}
            if(inherited!=null)sa=sa with{GridMs=(long)Math.Round(inherited.GridMs),Bpm=inherited.Bpm};
            tempo=sa.Bpm/sb.Bpm;
            if(tempo is <.94 or >1.06)throw new ArgumentException("Audio-Raster benötigt mehr als 6 % Tempoanpassung; Übergang bitte manuell prüfen.");
            var smooth=style=="smooth";
            var bar=240000/sa.Bpm;
            var plan=ElectronicTransitionPlanner.Plan(a,b,wa,wb,sa,sb,style,manual==null?earliestStartMs:0,requestedBars);
            var localA=LocalBeatGrid.Analyze(wa,a.DurationMs,a.Bpm.GetValueOrDefault(),plan.StartMs,plan.EndMs);
            var localB=LocalBeatGrid.Analyze(wb,b.DurationMs,b.Bpm.GetValueOrDefault(),0,Math.Min(b.DurationMs*.25,Math.Max(30000,plan.EndMs-plan.StartMs)));
            var anchorA=inherited!=null?new LocalBeatEstimate(inherited.Bpm,inherited.GridMs%(60000/inherited.Bpm),inherited.GridMs,1,0,true):LocalBeatGrid.Analyze(wa,a.DurationMs,a.Bpm.GetValueOrDefault(),0,Math.Min(60000,a.DurationMs*.25));
            var verified=localA.Reliable&&localB.Reliable&&anchorA.Reliable&&Math.Abs(anchorA.Bpm/localA.Bpm-1)<.0015;
            var checkAt=(plan.StartMs+plan.EndMs)*.5;var anchorBeat=60000/anchorA.Bpm;var outroBeat=60000/localA.Bpm;var anchorAt=anchorA.FirstBeatMs+Math.Round((checkAt-anchorA.FirstBeatMs)/anchorBeat)*anchorBeat;var outroAt=localA.PhaseMs+Math.Round((checkAt-localA.PhaseMs)/outroBeat)*outroBeat;
            if(Math.Abs(anchorAt-outroAt)>30)verified=false;
            if(manual==null&&verified)
            {
                var beatA=60000/localA.Bpm;var phaseDelta=localA.PhaseMs-anchorA.FirstBeatMs;phaseDelta-=Math.Round(phaseDelta/beatA)*beatA;var aEpoch=anchorA.FirstBeatMs+phaseDelta;
                sa=sa with{Bpm=localA.Bpm,GridMs=sa.Confidence>=.65?RefineEpoch(sa,localA):(long)Math.Round(Math.Max(0,aEpoch))};sb=sb with{Bpm=localB.Bpm,GridMs=sb.Confidence>=.65?RefineEpoch(sb,localB):(long)Math.Round(localB.FirstBeatMs)};
                tempo=sa.Bpm/sb.Bpm;if(tempo is <.94 or >1.06)throw new ArgumentException("Gemessene lokale Tempi liegen außerhalb des Sync-Bereichs.");
                plan=ElectronicTransitionPlanner.Plan(a,b,wa,wb,sa,sb,style,earliestStartMs,requestedBars);
            }
            var markers=Validate(manual??new(plan.StartMs,plan.TradeMs,plan.EndMs,plan.IncomingMs),a,b,tempo);
            var note=plan.Profile+" · "+string.Join(" · ",plan.Warnings);
            var warnings=plan.Warnings.ToList();
            StemSection[]? sectionsA=SongStructureMap.Analyze(wa,sa),sectionsB=SongStructureMap.Analyze(wb,sb);VocalActivity[]? vocalsA=null,vocalsB=null;double[]? kickReturnsA=null,kickReturnsB=null;ElasticKickAlignment? elastic=null;BeatPairFit? pairFit=null;double? timingCorrection=null;VocalActivity[] vocalDuck=[];StemVocalReport? stemReport=null;StemArrangementPlan? stemPlan=null;GuidedKickEvidence? guidedA=null,guidedB=null;
            var requiresReview=manual==null&&(!verified||allowStemBeatSync);
            if(requiresReview)warnings.Add($"Lokale Beat-Ausrichtung nicht belegt (A {localA.Coverage:P0}, B {localB.Coverage:P0}); keine automatische Überblendung ohne Prüfung.");
            if(verified)note+=$" · Lokale Kick-Raster: {localA.Bpm:0.###} / {localB.Bpm:0.###} BPM, Restdrift {localA.DriftMs:0}/{localB.DriftMs:0} ms";
            double? learnedBars=null;
            if(manual==null&&requestedBars==0){try{var learningRoot=Environment.GetEnvironmentVariable("CRATEBASE_DATA_DIR")??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase");learnedBars=await new DjLearningStore(Path.Combine(learningRoot,"dj-learning")).PreferredBarsAsync(a.GenreRaw??"",b.GenreRaw??"",sa.Bpm,ct);}catch(Exception ex) when(ex is IOException or System.Text.Json.JsonException){warnings.Add("Lokale Stilvorlagen nicht lesbar; reine Audioanalyse aktiv.");}}
            if(stemAnalysis||manual==null&&allowStemBeatSync)
            {
                if(manual==null&&allowStemBeatSync)verified=false;
                StemVocalReport? report=null;
                using(var budget=CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    budget.CancelAfter(TimeSpan.FromSeconds(60));
                    try
                    {
                        var data=Environment.GetEnvironmentVariable("CRATEBASE_DATA_DIR")??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase");
                        var outroEvidence=sa.Phrases.Where(p=>p.AudioEvidence&&p.PositionMs>=a.DurationMs*.5&&p.PositionMs<markers.EndMs).OrderByDescending(p=>p.PositionMs).Take(4).Select(p=>(double)p.PositionMs).DefaultIfEmpty(markers.StartMs).Min();
                        var analysisBars=Math.Max(64,(requestedBars>0?requestedBars:ElectronicTransitionPlanner.OverlapBars(a,b,style))*2);
                        var probeStartA=Math.Max(0,Math.Min(Math.Min(markers.StartMs-8*bar,outroEvidence),markers.EndMs-analysisBars*bar));
                        var probeStartB=manual==null?0:markers.IncomingMs;
                        var incomingEvidence=sb.Phrases.Where(p=>p.AudioEvidence&&p.PositionMs>probeStartB).OrderBy(p=>p.PositionMs).Take(6).Select(p=>(double)p.PositionMs).DefaultIfEmpty(b.DurationMs*.5).Max();
                        var probeEndB=Math.Min(b.DurationMs,Math.Max(probeStartB+(markers.EndMs-probeStartA)*tempo,incomingEvidence+8*240000/sb.Bpm));
                        report=await new StemVocalProbe(data,ffmpeg).AnalyzeAsync(fileA,fileB,probeStartA,markers.EndMs,probeStartB,probeEndB,budget.Token);
                    }
                    catch(OperationCanceledException) when(!ct.IsCancellationRequested){requiresReview=true;warnings.Add("Stem-Voranalyse überschreitet 60 Sekunden; Vocalfreiheit ungeprüft – Freigabe erforderlich");}
                    catch(IOException ex){requiresReview=true;warnings.Add(ex.Message+" · Freigabe erforderlich");}
                }
                stemReport=report;if(report!=null)
                {
                    if(manual==null&&report.Windows[0].DrumGrid(a.Bpm.GetValueOrDefault()) is {Reliable:true} da&&report.Windows[1].DrumGrid(b.Bpm.GetValueOrDefault()) is {Reliable:true} db)
                    {
                        localA=da;localB=db;var beat=60000/da.Bpm;var delta=da.PhaseMs-anchorA.FirstBeatMs;delta-=Math.Round(delta/beat)*beat;
                        sa=sa with{Bpm=da.Bpm,GridMs=sa.Confidence>=.65?RefineEpoch(sa,da):(long)Math.Max(0,Math.Round(anchorA.FirstBeatMs+delta))};sb=sb with{Bpm=db.Bpm,GridMs=sb.Confidence>=.65?RefineEpoch(sb,db):(long)Math.Round(db.FirstBeatMs)};tempo=sa.Bpm/sb.Bpm;
                        if(tempo is <.94 or >1.06)throw new ArgumentException("Drum-Stems benötigen mehr als 6 % Tempoanpassung.");
                        var timedA=Timed(a,wa);timedA.DurationMs=(int)Math.Min(a.DurationMs,da.LastBeatMs+beat);
                        plan=ElectronicTransitionPlanner.Plan(timedA,b,wa,wb,sa,sb,style,earliestStartMs,requestedBars);markers=Validate(new(plan.StartMs,plan.TradeMs,plan.EndMs,plan.IncomingMs),a,b,tempo);bar=240000/sa.Bpm;
                        verified=true;requiresReview=false;warnings=plan.Warnings.ToList();note=plan.Profile+$" · Drum-Stem-Sync: {da.Bpm:0.###}/{db.Bpm:0.###} BPM, Restdrift {da.DriftMs:0}/{db.DriftMs:0} ms";
                    }
                    if(manual==null)
                    {
                        var arrangementEndLimit=markers.EndMs;
                        var arrangement=StemArrangementPlanner.Plan(a,b,sa,sb,report,plan,earliestStartMs,requestedBars,arrangementEndLimit,learnedBars,allowVocalDucking:true);
                        // A break outside the proposed overlap must not invalidate its outro.
                        // Fit the actual two intervals, replan on those grids, then verify again.
                        var referenceA=report.Windows[0].DrumGrid(a.Bpm.GetValueOrDefault());var referenceB=report.Windows[1].DrumGrid(b.Bpm.GetValueOrDefault());
                        double? hintA=inherited?.GridMs??(referenceA?.Reliable==true?referenceA.FirstBeatMs:null);double? hintB=referenceB?.Reliable==true?referenceB.FirstBeatMs:null;
                        for(var iteration=0;iteration<2;iteration++)
                        {
                            var proposed=arrangement.Plan;
                            var fitA=report.Windows[0].DrumGrid(sa.Bpm,proposed.StartMs,proposed.EndMs,hintA);
                            var fitB=report.Windows[1].DrumGrid(sb.Bpm,proposed.IncomingMs,proposed.IncomingMs+(proposed.EndMs-proposed.StartMs)*tempo,hintB);
                            if(fitA is not{Reliable:true}||fitB is not{Reliable:true}){verified=false;break;}
                            double Align(double epoch,LocalBeatEstimate fit){var beat=60000/fit.Bpm;var delta=fit.PhaseMs-epoch;delta-=Math.Round(delta/beat)*beat;return Math.Max(0,epoch+delta);}
                            sa=sa with{Bpm=fitA.Bpm,GridMs=(long)Math.Round(Align(sa.GridMs,fitA))};
                            sb=sb with{Bpm=fitB.Bpm,GridMs=(long)Math.Round(Align(sb.GridMs,fitB))};tempo=sa.Bpm/sb.Bpm;
                            if(tempo is <.94 or >1.06)throw new ArgumentException("Lokale Drum-Raster benötigen mehr als 6 % Tempoanpassung.");
                            arrangement=StemArrangementPlanner.Plan(a,b,sa,sb,report,proposed,earliestStartMs,requestedBars,arrangementEndLimit,learnedBars,allowVocalDucking:true);
                            var final=arrangement.Plan;
                            verified=report.Windows[0].DrumGrid(sa.Bpm,final.StartMs,final.EndMs,hintA) is{Reliable:true}
                                &&report.Windows[1].DrumGrid(sb.Bpm,final.IncomingMs,final.IncomingMs+(final.EndMs-final.StartMs)*tempo,hintB) is{Reliable:true};
                        }
                        plan=arrangement.Plan;
                        GuidedKickEvidence? kicksA=null,kicksB=null;
                        if(rhythmA!=null&&rhythmB!=null)
                        {
                            for(var iteration=0;iteration<2;iteration++)
                            {
                                kicksA=GuidedKickGrid.Evidence(report.Windows[0],rhythmA,sa.Bpm,plan.StartMs,plan.EndMs);
                                kicksB=GuidedKickGrid.Evidence(report.Windows[1],rhythmB,sb.Bpm,plan.IncomingMs,plan.IncomingMs+(plan.EndMs-plan.StartMs)*tempo);
                                if(kicksA?.Grid.Reliable!=true||kicksB?.Grid.Reliable!=true)break;
                                sa=sa with{Bpm=kicksA.Grid.Bpm,GridMs=RefineEpoch(sa,kicksA.Grid)};sb=sb with{Bpm=kicksB.Grid.Bpm,GridMs=RefineEpoch(sb,kicksB.Grid)};tempo=sa.Bpm/sb.Bpm;
                                if(tempo is <.94 or >1.06)throw new ArgumentException("Gemessene Kick-Tempi liegen außerhalb des Sync-Bereichs.");
                                arrangement=StemArrangementPlanner.Plan(a,b,sa,sb,report,plan,earliestStartMs,requestedBars,arrangementEndLimit,learnedBars,allowVocalDucking:true);plan=arrangement.Plan;
                            }
                            kicksA=GuidedKickGrid.Evidence(report.Windows[0],rhythmA,sa.Bpm,plan.StartMs,plan.EndMs);
                            kicksB=GuidedKickGrid.Evidence(report.Windows[1],rhythmB,sb.Bpm,plan.IncomingMs,plan.IncomingMs+(plan.EndMs-plan.StartMs)*tempo);
                        }
                        stemPlan=arrangement;guidedA=kicksA;guidedB=kicksB;BeatPairFit Compare()=>kicksA?.Grid.Reliable==true&&kicksB?.Grid.Reliable==true?GuidedKickGrid.Compare(kicksA,kicksB,plan.StartMs,plan.EndMs,plan.IncomingMs,tempo):BeatPairAlignment.Analyze(report.Windows[0],report.Windows[1],plan.StartMs,plan.EndMs,plan.IncomingMs,tempo,sa.Bpm);
                        pairFit=Compare();
                        if(pairFit.Reliable)
                        {
                            var shift=pairFit.OffsetMs*tempo;var entry=plan.IncomingMs+shift;
                            if(entry>=0&&entry+(plan.EndMs-plan.StartMs)*tempo<=report.Windows[1].StartMs+report.Windows[1].StepMs*report.Windows[1].Energy.Length)
                            {
                                timingCorrection=shift;plan=plan with{IncomingMs=entry};sb=sb with{GridMs=(long)Math.Round(Math.Max(0,sb.GridMs+shift))};
                                pairFit=Compare();
                            }
                        }
                        // Correlation across a long interval can look good even
                        // when the entrance itself is drumless or offbeat.
                        // Keep it diagnostic; automatic release needs real kicks.
                        verified=pairFit.Reliable&&Math.Abs(pairFit.OffsetMs)<=8&&guidedA?.Grid.Reliable==true&&guidedB?.Grid.Reliable==true;
                        if((!verified||!arrangement.Safe)&&rhythmA!=null&&rhythmB!=null&&arrangement.Candidates is {} options)
                        {
                            var alternative=KickVerifiedPlanSelector.Choose(options,report,rhythmA,rhythmB,sa.Bpm,sb.Bpm,ct);
                            if(alternative!=null)
                            {
                                plan=alternative.Plan;guidedA=alternative.A;guidedB=alternative.B;pairFit=alternative.Pair;tempo=alternative.Tempo;timingCorrection=alternative.CorrectionMs;
                                sa=sa with{Bpm=alternative.A.Grid.Bpm,GridMs=RefineEpoch(sa,alternative.A.Grid)};sb=sb with{Bpm=alternative.B.Grid.Bpm,GridMs=RefineEpoch(sb,alternative.B.Grid)};
                                arrangement=arrangement with{Plan=plan,Safe=true};stemPlan=arrangement;verified=true;
                            }
                        }
                        if(!verified&&arrangement.Safe&&rhythmA!=null&&rhythmB!=null){
                            var map=ElasticKickMap.Analyze(report.Windows[0],report.Windows[1],rhythmA,rhythmB,sa.Bpm,sb.Bpm,plan.StartMs,plan.EndMs,plan.IncomingMs);
                            if(map!=null&&map.EndMs-plan.TradeMs>=4*240000/sa.Bpm&&Math.Abs(map.StartMs-plan.StartMs)<60000/sa.Bpm*.2){
                                elastic=map;tempo=map.Tempo;plan=plan with{StartMs=map.StartMs,IncomingMs=map.IncomingMs,EndMs=map.EndMs,TradeMs=map.StartMs+map.Anchors.MinBy(t=>Math.Abs(map.StartMs+t.TargetMs-plan.TradeMs))!.TargetMs};verified=true;
                                pairFit=new(0,map.DriftMs,map.Coverage,true,"elastic-measured-kick-map");
                            }
                        }
                        if(verified&&elastic==null&&guidedA!=null&&guidedB!=null){
                            var refinement=VerifiedPhaseRefinement.Create(guidedA,guidedB,plan.StartMs,plan.EndMs,plan.IncomingMs,tempo);

                            if(refinement!=null&&refinement.SourceEndMs<=Math.Min(b.DurationMs,report.Windows[1].StartMs+report.Windows[1].StepMs*report.Windows[1].Energy.Length)){elastic=refinement;tempo=refinement.Tempo;}
                        }
                        markers=Validate(new(plan.StartMs,plan.TradeMs,plan.EndMs,plan.IncomingMs),a,b,tempo);
                        kickReturnsA=arrangement.KickReturnsA;kickReturnsB=StemArrangementPlanner.KickReturns(report.Windows[1],sb.Bpm,sb.GridMs);
                        requiresReview=!verified||!arrangement.Safe;warnings=plan.Warnings.ToList();
                        if(!verified)warnings.Add($"Direkter Kick-Paarvergleich nicht bestätigt: Versatz {pairFit.OffsetMs:0.#} ms, Drift {pairFit.DriftMs:0.#} ms, Paarwert {pairFit.Correlation:0.00}. Keine automatische Überblendung ohne Prüfung.");
                        note=plan.Profile+(elastic!=null?$" · Elastischer Kick-Abgleich mit {elastic.Anchors.Length} Zeitankern · ursprüngliche Drift {elastic.DriftMs:0.#} ms": " · Kick-Paarvergleich "+(verified?"bestätigt":"nicht bestätigt")+$" · Restversatz {pairFit.OffsetMs:0.#} ms / Drift {pairFit.DriftMs:0.#} ms");
                    }
                    vocalsA=report.Windows[0].Regions();vocalsB=report.Windows[1].Regions();sectionsA=SongStructureMap.Overlay(sectionsA!,StemSectionMap.Analyze(report.Windows[0],sa.Bpm,sa.GridMs,a.DurationMs));sectionsB=SongStructureMap.Overlay(sectionsB!,StemSectionMap.Analyze(report.Windows[1],sb.Bpm,sb.GridMs,b.DurationMs));
                    if(markers.StartMs<report.Windows[0].StartMs-5||markers.EndMs>report.Windows[0].StartMs+report.Windows[0].Energy.Length*report.Windows[0].StepMs+5||markers.IncomingMs<report.Windows[1].StartMs-5||markers.IncomingMs+(markers.EndMs-markers.StartMs)*tempo>report.Windows[1].StartMs+report.Windows[1].Energy.Length*report.Windows[1].StepMs+5)
                    {requiresReview=true;warnings.Add("Stem-Voranalyse deckt den Übergang nicht vollständig ab; Vocalfreiheit außerhalb des Analysefensters ungeprüft.");}
                    var collision=0.0;for(var time=markers.StartMs;time<markers.EndMs;time+=250)if(report.Windows[0].VocalAt(time)&&report.Windows[1].VocalAt(elastic?.SourceAtTarget(time)??(markers.IncomingMs+(time-markers.StartMs)*tempo)))collision+=250;
                    vocalDuck=VocalHandoff.Collisions(report,markers.StartMs,markers.TradeMs,markers.EndMs,markers.IncomingMs,tempo,elastic==null?null:elastic.SourceAtTarget);
                    var ducked=vocalDuck.Sum(r=>r.EndMs-r.StartMs);
                    if(markers.EndMs-markers.StartMs>128000)vocalDuck=[];
                    if(collision>=750&&(vocalDuck.Length==0||collision-ducked>=750)){requiresReview=true;warnings.Add($"Stem-Voranalyse: {collision/1000:0.#} Sekunden mögliche überlappende Vocals vor der sicheren Stem-Übergabe. Prüfung erforderlich.");}
                    note+=$" · Stem-Voranalyse {report.Device}: {report.ElapsedSeconds:0.#} s · "+(collision>=750?vocalDuck.Length>0?"ausgehende Vocals werden nach Basswechsel gezielt reduziert":"mögliche Vocalüberlagerung – Prüfung nötig":"keine längere gleichzeitige Vocalaktivität erkannt (keine Garantie)");
                }
            }
            if(manual==null&&markers.EndMs-markers.TradeMs+5<4*240000/sa.Bpm)
            {requiresReview=true;warnings.Add("Weniger als 4 Takte Ausblendzeit nach dem Basswechsel; kein automatischer Übergang mit abruptem Ausstieg.");}
            if(manual==null&&requestedBars>0&&plan.OverlapBars<requestedBars){requiresReview=true;warnings.Add($"Gewünscht: {requestedBars} Takte; im Intro/Outro passen nur {plan.OverlapBars}. Keine stillschweigend verkürzte Überblendung ohne Freigabe.");}
            if(Math.Abs(tempo-1)>.005)note+=" Tempo von B wird im Übergang angepasst und danach auf Originaltempo zurückgesetzt; Tempowechsel kann hörbar sein.";
            string N(double n)=>n.ToString("0.######",CultureInfo.InvariantCulture);
            var duration=(markers.EndMs-markers.StartMs)/1000;var tradeSeconds=(markers.TradeMs-markers.StartMs)/1000;
            var bassFade=Math.Min(duration,BassTradeDsp.HandoffSeconds(sa.Bpm,smooth));
            note+=smooth?" · Basswechsel über 4 Beats":" · Basswechsel über 1 Beat";
            if(requiresReview&&deferRejectedRender)
            {
                var draftInfo=new RoomMixInfo(key,b.Id,markers,tempo,smooth?"smooth":"short",note,a.Id,sa.GridMs,sb.GridMs,sa.Bpm,sb.Bpm,plan.OverlapBars,plan.Confidence,warnings.ToArray(),vocalsA,vocalsB,true,verified,kickReturnsA,kickReturnsB,pairFit?.OffsetMs,pairFit?.DriftMs,pairFit?.Correlation,timingCorrection,pairFit?.Method,sectionsA,sectionsB,TimingAnchors:elastic?.Anchors);
                var draftKey=key;
                return new(draftInfo,"",Peaks(wa),Peaks(wb),a.DurationMs,b.DurationMs,wa,wb,
                    token=>Prepare(draftKey,directory,fileA,fileB,a,b,style,manual,ffmpeg,token,earliestStartMs,pinnedKeys,stemAnalysis,allowStemBeatSync,inheritedAnchor,requestedBars));
            }
            // FFmpeg's rubberband filter uses real-time mode without the offline
            // study/keyframe pass. Prepare B separately so measured attacks can
            // be tied to output sample positions before the mix is published.
            var tempoGraph=$"[1:a]{AudioSampleClock.Slice(markers.IncomingMs,markers.IncomingMs+(duration+.1)*1000)}[bfull];";
            double? renderedAdvance=null;IReadOnlyList<TempoAnchor>? processorAnchors=null;
            var anchors=elastic?.Anchors.ToList()??new List<TempoAnchor>();
            // Stable measured grids need a constant tempo correction, not a
            // new local speed change at each slightly different kick transient.
            // Do not process a stable, already aligned pair just because kick
            // anchors exist: needless time stretching can shift/smear its attacks.
            if(!OfflineTempoRenderer.NeedsStretch(tempo,duration*1000,elastic!=null)){tempo=1;anchors.Clear();note+=" · Originaltempo beibehalten: Tempoabweichung über den Mix höchstens 2 ms";}
            if(OfflineTempoRenderer.NeedsStretch(tempo,duration*1000,elastic!=null))
            {
                var data=Environment.GetEnvironmentVariable("CRATEBASE_DATA_DIR")??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase");
                var executable=await new ManagedRubberBandRuntime(data).EnsureAsync(ct);
                tempoInput=Path.Combine(directory,Guid.NewGuid().ToString("N")+".tempo.wav");
                await OfflineTempoRenderer.RenderAsync(ffmpeg,executable,fileB,tempoInput,markers.IncomingMs,(duration+.1)*1000,tempo,anchors,ct);
                tempoGraph="[2:a]aresample=44100[bfull];";note+=" · Offline-R3-Tempo"+(anchors.Count>=24?" mit gemessenen Kick-Zeitankern":"");
                if(verified&&stemReport!=null&&rhythmA!=null){
                    var measured=await DirectStretchProof.CheckAsync(ffmpeg,fileB,tempoInput,markers.IncomingMs,markers.EndMs-markers.StartMs,tempo,anchors,sa.Bpm,ct,guidedA?.TimesMs.Where(t=>t>=markers.StartMs&&t<markers.EndMs).Select(t=>t-markers.StartMs).ToArray());
                    for(var correctionPass=0;correctionPass<2&&!measured.Verified&&measured.ReliableReference&&measured.CheckedKicks>=12;correctionPass++){
                        processorAnchors=StretchFeedback.Correct(measured,duration*1000,tempo,anchors,processorAnchors);
                        if(processorAnchors!=null){
                            await OfflineTempoRenderer.RenderAsync(ffmpeg,executable,fileB,tempoInput,markers.IncomingMs,(duration+.1)*1000,tempo,processorAnchors,ct);
                            measured=await DirectStretchProof.CheckAsync(ffmpeg,fileB,tempoInput,markers.IncomingMs,markers.EndMs-markers.StartMs,tempo,anchors,sa.Bpm,ct,guidedA?.TimesMs.Where(t=>t>=markers.StartMs&&t<markers.EndMs).Select(t=>t-markers.StartMs).ToArray());
                            note+=$" · lokale Audio-Nachberechnung {correctionPass+1}";
                        }else break;
                    }
                    if(measured.CheckedKicks>0)note+=$" · Tempoverarbeitung: {measured.CheckedKicks} Attacken geprüft, größte zusätzliche Abweichung {measured.MaxLocalErrorMs:0.#} ms";
                    if(!measured.Verified){verified=false;requiresReview=true;warnings.Add($"Gerendertes Audio nicht sicher synchron: Versatz {measured.AdvanceMs:0.#} ms, Streuung {measured.SpreadMs:0.#} ms, Ähnlichkeit zum Original {measured.Correlation:P0}, größter lokaler Kick-Versatz {measured.MaxLocalErrorMs:0.#} ms ({measured.CheckedKicks} geprüft).");}
                    else{
                        renderedAdvance=measured.AdvanceMs;var advance=measured.AdvanceMs;
                        // Remove processor latency from the rendered signal only.
                        // Source cues, timing anchors and handoff position already describe
                        // the intended musical timeline; advancing them again double-counts it.
                        tempoGraph=advance>=0?$"[2:a]atrim=start={N(advance/1000)},asetpts=PTS-STARTPTS,aresample=44100[bfull];":$"[2:a]adelay={N(-advance)}:all=1,aresample=44100[bfull];";
                        note+=$" · Nach Tempoverarbeitung gemessen: {advance:0.#} ms kompensiert, Streuung {measured.SpreadMs:0.#} ms";
                    }
                }
            }
            else tempo=1;
            if(vocalDuck.Length>0&&!requiresReview){
                var data=Environment.GetEnvironmentVariable("CRATEBASE_DATA_DIR")??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase");
                vocalInput=Path.Combine(directory,Guid.NewGuid().ToString("N")+".vocals.wav");
                await new StemVocalProbe(data,ffmpeg).RenderVocalsAsync(fileA,markers.StartMs,markers.EndMs,vocalInput,ct);
                note+=" · Vocal-Stem A bei Kollision nach Basswechsel auf 10 %; Instrumental bleibt erhalten";
            }
            // Filter complete A before splitting prefix/tail, keeping crossover state.
            var aGraph=$"[0:a]{AudioSampleClock.BaseFilter}[aoriginal];";
            aGraph+=vocalInput==null?"[aoriginal]anull[afull];":VocalHandoff.Subtract("aoriginal",(tempoInput==null?2:3)+":a","afull",vocalDuck,markers.StartMs,60000/sa.Bpm);
            var graph=aGraph+BassTradeDsp.Split("afull","alf","ahf")+
                "[alf]asplit=2[alp][alt];[ahf]asplit=2[ahp][aht];"+
                $"[alp][ahp]amix=inputs=2:normalize=0,atrim=end={N(markers.StartMs/1000)},asetpts=PTS-STARTPTS[p];"+
                $"[alt]atrim=start={N(markers.StartMs/1000)}:end={N(markers.EndMs/1000)},asetpts=PTS-STARTPTS[al];"+
                $"[aht]atrim=start={N(markers.StartMs/1000)}:end={N(markers.EndMs/1000)},asetpts=PTS-STARTPTS[ah];"+
                tempoGraph+
                BassTradeDsp.Split("bfull","blm","bhm")+
                $"[blm]atrim=duration={N(duration)},asetpts=PTS-STARTPTS[bl];[bhm]atrim=duration={N(duration)},asetpts=PTS-STARTPTS[bh];"+
                $"[1:a]{AudioSampleClock.BaseFilter}[bsource];"+BassTradeDsp.Split("bsource","btl","bth")+
                $"[btl][bth]amix=inputs=2:normalize=0,atrim=start={N(markers.IncomingMs/1000+duration*tempo)}:duration=3,asetpts=PTS-STARTPTS[bridge];"+
                BassTradeDsp.Blend("al","ah","bl","bh",duration,tradeSeconds,bassFade,"m")+
                "[p][m][bridge]concat=n=3:v=0:a=1,alimiter=limit=0.98:level=false:latency=true[out]";
            // A preparation may gain better beat/stem evidence later. Audio is identified by
            // the actual graph and markers, not merely the requested source pair.
            key=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key+"|offline-r3-v2|"+graph+"|"+System.Text.Json.JsonSerializer.Serialize(new{Intended=anchors,Processor=processorAnchors}))));
            var output=Path.Combine(directory,key+".flac");var part=output+".part";
            var info=new RoomMixInfo(key,b.Id,markers,tempo,smooth?"smooth":"short",note,a.Id,sa.GridMs,sb.GridMs,sa.Bpm,sb.Bpm,plan.OverlapBars,plan.Confidence,warnings.ToArray(),vocalsA,vocalsB,requiresReview,verified,kickReturnsA,kickReturnsB,pairFit?.OffsetMs,pairFit?.DriftMs,pairFit?.Correlation,timingCorrection,pairFit?.Method,sectionsA,sectionsB,TimingAnchors:anchors.Count>=24?anchors.ToArray():null,RenderedAdvanceMs:renderedAdvance);
            if(!File.Exists(output))
            {
                var processInfo=new ProcessStartInfo(ffmpeg){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true};
                foreach(var arg in new[]{"-nostdin","-v","error","-y","-i",fileA,"-i",fileB})processInfo.ArgumentList.Add(arg);
                if(tempoInput!=null){processInfo.ArgumentList.Add("-i");processInfo.ArgumentList.Add(tempoInput);}
                if(vocalInput!=null){processInfo.ArgumentList.Add("-i");processInfo.ArgumentList.Add(vocalInput);}
                foreach(var arg in new[]{"-filter_complex",graph,"-map","[out]","-ac","2","-ar","44100","-c:a","flac","-f","flac",part})processInfo.ArgumentList.Add(arg);
                using var process=Process.Start(processInfo)??throw new IOException("Automix-Encoder nicht gestartet.");
                using var cancel=ct.Register(()=>{try{if(!process.HasExited)process.Kill(true);}catch(InvalidOperationException){}});
                var errors=process.StandardError.ReadToEndAsync();var stdout=process.StandardOutput.ReadToEndAsync();
                try{await process.WaitForExitAsync(ct);await stdout;if(process.ExitCode!=0)throw new IOException((await errors)[..Math.Min((await errors).Length,600)]);ct.ThrowIfCancellationRequested();File.Move(part,output,true);}
                finally{if(!process.HasExited)process.Kill(true);if(File.Exists(part))File.Delete(part);}
            }
            // Keep timing evidence with the audio after the room has moved on.
            await File.WriteAllTextAsync(output+".plan.json",System.Text.Json.JsonSerializer.Serialize(info),ct);if(Environment.GetEnvironmentVariable("CRATEBASE_MIX_DIAGNOSTICS")=="1")await File.WriteAllTextAsync(output+".debug.json",System.Text.Json.JsonSerializer.Serialize(new{a,b,sa,sb,rhythmA,rhythmB,stemReport,stemPlan,guidedA,guidedB}),ct);
            return new(info,output,Peaks(wa),Peaks(wb),a.DurationMs,b.DurationMs,wa,wb);
        }
        finally{try{if(tempoInput!=null&&File.Exists(tempoInput))File.Delete(tempoInput);if(vocalInput!=null&&File.Exists(vocalInput))File.Delete(vocalInput);}catch(IOException){}finally{Gate.Release();}}
    }
    private static float[][] Peaks(WaveformData w)=>Enumerable.Range(0,Math.Min(1600,w.Columns.Count)).Select(i=>{var count=Math.Min(1600,w.Columns.Count);var block=w.Columns.Skip(i*w.Columns.Count/count).Take(Math.Max(1,(i+1)*w.Columns.Count/count-i*w.Columns.Count/count)).ToArray();return new[]{block.Max(c=>c.Low),block.Max(c=>c.Mid),block.Max(c=>c.High)};}).ToArray();
    internal static void EvictOldMixes(string directory,IReadOnlySet<string> pinnedKeys,long budget=1024L*1024*1024)
    {
        var root=Path.GetFullPath(directory);var files=new DirectoryInfo(root).EnumerateFiles("*.flac").ToArray();var total=files.Sum(f=>f.Length);
        if(total<=budget)return;
        foreach(var file in files.OrderBy(f=>f.LastWriteTimeUtc))
        {
            var key=Path.GetFileNameWithoutExtension(file.Name);
            if(key.Length!=64||!key.All(Uri.IsHexDigit)||pinnedKeys.Contains(key)||file.LastWriteTimeUtc>DateTime.UtcNow.AddMinutes(-10)||!string.Equals(file.DirectoryName,root,StringComparison.OrdinalIgnoreCase))continue;
            try{var size=file.Length;file.Delete();total-=size;if(File.Exists(file.FullName+".plan.json"))File.Delete(file.FullName+".plan.json");}catch(IOException){}catch(UnauthorizedAccessException){}
            if(total<=budget*.75)break;
        }
    }
}
