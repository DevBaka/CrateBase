using Cratebase.Core.Models;
namespace Cratebase.Server;
public sealed partial class LibraryServer
{
    public async Task ShareSessionSourcesAsync(long root,string? folder=null,CancellationToken ct=default,IProgress<Cratebase.Core.Abstractions.ScanProgress>? progress=null)
    {
        if(Collaboration==null)throw new InvalidOperationException("Collab nicht verfügbar.");
        var host=await PrepareSharingAsync(ct);await Collaboration.PublishLocalSessionSourcesAsync(root,host,folder,ct,progress);
    }
}
