namespace Cratebase.Core.Models;
public sealed record SharedPlaylistEdit(string Action,long? Id=null,long? ParentId=null,string? Name=null,bool Folder=false,long[]? TrackIds=null,string Actor="",Guid? OperationId=null,Guid? GrantId=null,string? PayloadHash=null);
public sealed class SharedEditConflictException():InvalidOperationException("Collection wurde inzwischen geändert. Aktualisieren und erneut entscheiden.");
