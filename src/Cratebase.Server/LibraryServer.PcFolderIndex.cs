using System.Collections.Concurrent;
using System.Text.Json;
using Cratebase.Core.Abstractions;
using Cratebase.Core.Models;
namespace Cratebase.Server;

public sealed record PcFolderIndexState(string Path,string Stage,ScanProgress Progress,string? Error=null);
public sealed partial class LibraryServer
{
    private sealed class PcProgress(Action<ScanProgress> report):IProgress<ScanProgress> {public void Report(ScanProgress value)=>report(value);}
    private sealed class PcFolderJob(string path,CancellationToken stop)
    {
        public readonly CancellationTokenSource Stop=CancellationTokenSource.CreateLinkedTokenSource(stop);
        public PcFolderIndexState State=new(path,"wartet",ScanProgress.Empty);
        public Task Work=Task.CompletedTask;
    }
    private readonly CancellationTokenSource pcIndexStop=new();
    private readonly SemaphoreSlim pcIndexGate=new(1,1);
    private readonly SemaphoreSlim pcFolderSettingsGate=new(1,1);
    private readonly ConcurrentDictionary<string,PcFolderJob> pcFolderJobs=new(StringComparer.OrdinalIgnoreCase);
    private readonly object pcFolderLock=new();
    public PcFolderIndexState[] PcFolderIndexes=>pcFolderJobs.Values.Select(j=>Volatile.Read(ref j.State)).OrderBy(s=>s.Path).ToArray();
    public void PausePcFolderIndexes(){foreach(var job in pcFolderJobs.Values)job.Stop.Cancel();}

    // Register the sharing scope immediately; indexing belongs to the server lifetime, not the wizard.
    public async Task AddPcShareFolderAsync(string folder,IProgress<ScanProgress>? progress=null,CancellationToken ct=default)
    {
        folder=Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if(IsVolumeRoot(folder))throw new ArgumentException("Bitte einen Musikunterordner auswählen, keine Laufwerkswurzel.");
        if(!Directory.Exists(folder))throw new DirectoryNotFoundException("Musikordner nicht erreichbar.");
        await pcFolderSettingsGate.WaitAsync(ct);
        try
        {
            var saved=JsonSerializer.Deserialize<string[]>(await collaborationState!.ReadAsync("pc-share-folders-v1",ct)??"[]")??[];
            await collaborationState.WriteAsync("pc-share-folders-v1",JsonSerializer.Serialize(saved.Append(folder).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()),ct);
        }
        finally{pcFolderSettingsGate.Release();}
        QueuePcFolderIndex(folder,progress);
    }
    private void QueuePcFolderIndex(string path,IProgress<ScanProgress>? progress=null)
    {
        lock(pcFolderLock)
        {
            if(pcIndexStop.IsCancellationRequested)return;
            if(pcFolderJobs.TryGetValue(path,out var previous)&&!previous.Work.IsCompleted)return;
            var job=new PcFolderJob(path,pcIndexStop.Token);pcFolderJobs[path]=job;
            job.Work=Task.Run(()=>RunPcFolderIndex(job,progress));
        }
    }
    private async Task ResumePcFolderIndexesAsync()
    {
        try
        {
            var saved=JsonSerializer.Deserialize<string[]>(await collaborationState!.ReadAsync("pc-share-folders-v1",pcIndexStop.Token)??"[]")??[];
            foreach(var path in saved.Where(p=>!IsVolumeRoot(p)&&Directory.Exists(p)))QueuePcFolderIndex(path);
        }
        catch(OperationCanceledException){}catch(Exception ex) when(ex is IOException or JsonException or ArgumentException){}
    }
    private async Task RunPcFolderIndex(PcFolderJob job,IProgress<ScanProgress>? observer)
    {
        var ct=job.Stop.Token;var path=job.State.Path;
        long changed=0;
        try
        {
        using var watcher=new FileSystemWatcher(path){IncludeSubdirectories=true,NotifyFilter=NotifyFilters.FileName|NotifyFilters.DirectoryName|NotifyFilters.LastWrite|NotifyFilters.Size};
        void Change(object sender,FileSystemEventArgs args)=>Interlocked.Increment(ref changed);
        watcher.Created+=Change;watcher.Deleted+=Change;watcher.Changed+=Change;watcher.Renamed+=(_,_)=>Interlocked.Increment(ref changed);watcher.Error+=(_,_)=>Interlocked.Increment(ref changed);
            watcher.EnableRaisingEvents=true;
            while(true)
            {
                var seen=Interlocked.Read(ref changed);
                await pcIndexGate.WaitAsync(ct);
                try
                {
                    // Reuse an existing containing index (including imported volume roots), never clone 100k rows into a new child root.
                    var candidates=(await roots.GetAllAsync(ct)).Where(r=>!r.SessionCache&&PcContains(r.Path,path)).ToArray();
                    LibraryRoot? root=null;var best=-1;
                    foreach(var candidate in candidates.OrderBy(r=>r.Id))
                    {
                        var known=await tracks.GetFingerprintsByPathAsync(candidate.Id,ct);var relative=Path.GetRelativePath(candidate.Path,path).Replace('\\','/');
                        var count=relative=="."?known.Count:known.Keys.Count(k=>k.StartsWith(relative.TrimEnd('/')+"/",StringComparison.OrdinalIgnoreCase));
                        if(count>best){best=count;root=candidate;}
                    }
                    root??=await roots.AddOrGetAsync(path,Path.GetFileName(path),ct);
                    Volatile.Write(ref job.State,new(path,"indexiert im Hintergrund",ScanProgress.Empty));
                    var notified=DateTime.MinValue;
                    var report=new PcProgress(p=>{Volatile.Write(ref job.State,new(path,"indexiert im Hintergrund",p));if(DateTime.UtcNow-notified>TimeSpan.FromSeconds(1)){notified=DateTime.UtcNow;observer?.Report(p);Notify();}});
                    await new Cratebase.Scanning.LibraryScanner(tracks,roots,new Cratebase.Tagging.TagLibTagReader()).ScanFolderAsync(root,path,report,ct);
                    Volatile.Write(ref job.State,job.State with{Stage="bereit · Änderungen werden nachgeführt"});Notify();
                }
                finally{pcIndexGate.Release();}
                var finished=DateTime.UtcNow;
                while(DateTime.UtcNow-finished<TimeSpan.FromMinutes(5))
                {
                    await Task.Delay(TimeSpan.FromSeconds(2),ct);
                    if(Interlocked.Read(ref changed)!=seen&&DateTime.UtcNow-finished>TimeSpan.FromSeconds(30))break;
                }
            }
        }
        catch(OperationCanceledException){Volatile.Write(ref job.State,job.State with{Stage="pausiert"});}
        catch(Exception ex){Volatile.Write(ref job.State,job.State with{Stage="Indexfehler",Error=ex.Message});}
    }
    private async Task DisposePcFolderIndexesAsync()
    {
        pcIndexStop.Cancel();Task[] pending;lock(pcFolderLock)pending=pcFolderJobs.Values.Select(j=>j.Work).ToArray();
        await Task.WhenAll(pending);
    }
}
