namespace Cratebase.Core.Models;
public sealed record SharedLibraryMember(long NodeId,long TrackId,int Position);
public sealed record SharedLibraryBatch(long Revision,PlaylistNode[]? Nodes=null,Track[]? Tracks=null,SharedLibraryMember[]? Members=null);
