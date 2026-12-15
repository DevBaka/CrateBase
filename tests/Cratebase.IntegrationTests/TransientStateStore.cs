using Cratebase.Core.Abstractions;
using Cratebase.Server;
internal sealed class TransientStateStore(IWorkspaceStateStore inner):IWorkspaceStateStore
{
 public int FailingReads,FailedReads;
 public Task<string?> ReadAsync(string key,CancellationToken ct=default){
  if(key==Collaboration.StateKey&&Volatile.Read(ref FailingReads)>0){Interlocked.Decrement(ref FailingReads);Interlocked.Increment(ref FailedReads);throw new IOException("Injected temporary metadata read failure");}
  return inner.ReadAsync(key,ct);
 }
 public Task WriteAsync(string key,string json,CancellationToken ct=default)=>inner.WriteAsync(key,json,ct);
}
