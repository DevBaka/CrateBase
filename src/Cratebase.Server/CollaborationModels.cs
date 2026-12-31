using Cratebase.Core.Models;
namespace Cratebase.Server;

public sealed record CollabCollection(Guid Id,string Name,long RootId,string? Directory=null,bool Shared=false);
public sealed record CollabRights(bool Stream=false,bool Download=false,bool EditPlaylists=false,bool ListenTogether=false,bool ApplyLibraryTags=false,bool QueueLinks=false);
public sealed record CollabGrant(Guid Id,string Label,long RootId,string KeyHash,CollabRights Rights,DateTime ExpiresUtc,string? TransportKey=null,LibraryTarget? Source=null);
public sealed record CollabInvitation(string Address,string Key,string? AlternateAddress=null,bool Encrypted=false,string[]? Addresses=null,string? Name=null,Guid? SharedId=null,string? SharedName=null,string? LibraryKey=null,CollabInvitation[]? Access=null,bool GranularAccess=false,bool AutoListen=false,bool PcSetup=false);
public sealed record CollabConnection(Guid Id,string Name,string Address,string Key,bool AllowHttp=false,CollabCatalog? Cached=null,string? AlternateAddress=null,bool Encrypted=false,string[]? Addresses=null,Guid? SessionSourceId=null);
public sealed record CollabNode(long Id,long? ParentId,string Name,bool Folder);
public sealed record CollabCatalog(Guid HostId,string Name,string Revision,long RootId,CollabRights Rights,CollabNode[] Nodes,bool DynamicRoot=false,int SnapshotVersion=0,Guid ViewerId=default,string SourceKind="collection",string? OwnerName=null,string? SourcePathLabel=null);
public sealed record CollabSnapshotPacket(string Kind,CollabCatalog? Catalog=null,CollabTrack[]? Tracks=null,SharedLibraryMember[]? Members=null,long TrackCount=0,long MemberCount=0);
public sealed record CollabTrack(long Id,string Title,string Artist,string? Album,string? Genre,string? SubGenre,double? Bpm,string? MusicalKey,
    string Format,int DurationMs,long Bytes,int? BitrateKbps,bool Club,bool Extended,bool Intro,bool Trash,string? Comment=null,string? Comment2=null,string? Color=null,int Rating=0,int? Year=null,bool Missing=false,bool Banger=false,string? ContentHash=null,bool Chill=false,bool Ok=false,bool Melodic=false,bool Abriss=false,bool Kinky=false,[property:System.Text.Json.Serialization.JsonPropertyName("goodvibes")] bool GoodVibes=false,bool Depressed=false,[property:System.Text.Json.Serialization.JsonPropertyName("remixbootleg")] bool RemixBootleg=false,bool Party=false,bool Classic=false,bool Dark=false,bool Uplifting=false,bool Oldschool=false,bool Love=false,bool Sadlove=false,bool Funny=false,bool Custom1=false,bool Custom2=false,bool Custom3=false,bool Custom4=false,bool Custom5=false,bool Custom6=false,bool Happylove=false,bool Remixrap=false,bool Remixmetal=false,bool Remixpop=false,bool Remixothers=false,bool Remixschlager=false)
{
    public string PeerTrashNote {get;init;}="";
    public string PeerBangerNote {get;init;}="";
    public string Availability=>Missing?"Beim Peer nicht erreichbar":"";
    public static CollabTrack From(Track t)=>new(t.Id,t.DisplayTitle,t.DisplayArtist,t.Album,t.GenreRaw,t.SubGenre,t.Bpm,t.MusicalKey,t.Format,t.DurationMs,t.FileSizeBytes,t.BitrateKbps,t.ClubReady,t.Extended,t.Intro,t.Trash,t.Comment,t.Comment2,t.ColorTag,t.Rating,t.Year,t.MissingSinceUtc.HasValue,t.Banger,Chill:t.Chill,Ok:t.Ok,Melodic:t.Melodic,Abriss:t.Abriss,Kinky:t.Kinky,GoodVibes:t.GoodVibes,Depressed:t.Depressed,RemixBootleg:t.RemixBootleg,Party:t.Party,Classic:t.Classic,Dark:t.Dark,Uplifting:t.Uplifting,Oldschool:t.Oldschool,Love:t.Love,Sadlove:t.Sadlove,Funny:t.Funny,Custom1:t.Custom1,Custom2:t.Custom2,Custom3:t.Custom3,Custom4:t.Custom4,Custom5:t.Custom5,Custom6:t.Custom6,Happylove:t.Happylove,Remixrap:t.Remixrap,Remixmetal:t.Remixmetal,Remixpop:t.Remixpop,Remixothers:t.Remixothers,Remixschlager:t.Remixschlager);
    public Track ToLocal()=>new(){Title=Title,Artist=Artist,Album=Album,GenreRaw=Genre,SubGenre=SubGenre,Bpm=Bpm,MusicalKey=MusicalKey,Format=Format,DurationMs=DurationMs,BitrateKbps=BitrateKbps,ClubReady=Club,Extended=Extended,Intro=Intro,Trash=Trash,Banger=Banger,Chill=Chill,Ok=Ok,Melodic=Melodic,Abriss=Abriss,Kinky=Kinky,GoodVibes=GoodVibes,Depressed=Depressed,RemixBootleg=RemixBootleg,Party=Party,Classic=Classic,Dark=Dark,Uplifting=Uplifting,Oldschool=Oldschool,Love=Love,Sadlove=Sadlove,Funny=Funny,Custom1=Custom1,Custom2=Custom2,Custom3=Custom3,Custom4=Custom4,Custom5=Custom5,Custom6=Custom6,Happylove=Happylove,Remixrap=Remixrap,Remixmetal=Remixmetal,Remixpop=Remixpop,Remixothers=Remixothers,Remixschlager=Remixschlager,Comment=Comment,Comment2=Comment2,ColorTag=Color,Rating=Rating,Year=Year,DateAddedUtc=DateTime.UtcNow,DateModifiedUtc=DateTime.UtcNow};
}
public sealed record CollabPage(CollabTrack[] Tracks,int Total);
public sealed record CollabEdit(string Action,long? Id=null,long? ParentId=null,string? Name=null,bool Folder=false,long[]? TrackIds=null);
public sealed record CollabAudit(DateTime At,string Actor,string Action,long? NodeId);
public sealed record CollabPending(Guid Id,CollabEdit Edit,string Baseline,string Status,string? Error,DateTime CreatedUtc,long? TemporaryId=null);
public sealed record CollabRelaySettings(bool Enabled=false,string Address="",Guid DeviceId=default,string DeviceKey="",bool AllowHttp=false,int Workers=4);
public sealed class CollabState
{
    public PeerTransferLimits TransferLimits {get;set;}=new();
    public long? PreferredDesktopRoom {get;set;}
    public bool? DesktopShared {get;set;}
    public Dictionary<Guid,DateTime> PeerSnapshotAt {get;set;}=[];
    public Dictionary<Guid,string> PeerReviewVersions {get;set;}=[];
    public int CollectionLayoutVersion {get;set;}
    public Dictionary<Guid,OwnProfileLink> OwnProfiles {get;set;}=[];
    public Dictionary<Guid,Guid> OwnProfileGrants {get;set;}=[];
    public Dictionary<string,OwnProfileFlag> OwnProfileFlags {get;set;}=[];
    public Dictionary<string,OwnProfileFlag> OwnProfilePending {get;set;}=[];
    public Dictionary<long,OwnProfileTrack> OwnProfileTracks {get;set;}=[];
    public Dictionary<string,OwnProfileAlias> OwnProfileAliases {get;set;}=[];
    public long OwnProfileJournal {get;set;}
    public long OwnProfileRevision {get;set;}
    public string? CollectionStorageDirectory {get;set;}
    public long[] ManagedStorageTrackIds {get;set;}=[];
    public string[] ManagedStorageDirectories {get;set;}=[];
    public string DisplayName {get;set;}="";
    public List<ReverseShareLease> ReverseShares {get;set;}=[];
    public string PublicHostAddress {get;set;}="";
    public Dictionary<long,LibraryTarget[]> SessionShareSelections {get;set;}=[];
    public Dictionary<string,string> CustomTagNames {get;set;}=new();
    public Guid HostId {get;set;}=Guid.NewGuid();
    public List<CollabCollection> Collections {get;set;}=[];
    public Guid? TaggedCollectionId {get;set;}
    public List<CollabGrant> Grants {get;set;}=[];
    public List<CollabConnection> Connections {get;set;}=[];
    public List<CollabAudit> Audit {get;set;}=[];
    public Dictionary<string,long> ImportedTracks {get;set;}=[];
    public CollabRelaySettings Relay {get;set;}=new();
    public Dictionary<string,CollabPersonalTags> PersonalTags {get;set;}=[];
    public Dictionary<Guid,string> DownloadFolders {get;set;}=[];
    public Dictionary<Guid,CollabInvitation> ReciprocalInvitations {get;set;}=[];
    public Dictionary<string,CollabReview[]> CachedReviews {get;set;}=[];
    public Dictionary<Guid,string> ArchiveFiles {get;set;}=[];
    public Dictionary<long,List<CollabCue>> TrackCues {get;set;}=[];
    public Dictionary<Guid,DateTime> ArchiveExports {get;set;}=[];
    public List<CollabReview> SharedReviews {get;set;}=[];
    public List<CollabActivity> Activities {get;set;}=[];
    public bool DirectSharingEnabled {get;set;}
    public int DirectSharingPort {get;set;}=5876;
    public List<CollabMirrorBinding> Mirrors {get;set;}=[];
    public Dictionary<string,long> SharedFiles {get;set;}=[];
    public Dictionary<long,string> FileHashes {get;set;}=[];
    public Dictionary<string,CollabPersonalTags> PendingReviews {get;set;}=[];
    public Dictionary<Guid,string> MirrorErrors {get;set;}=[];
    public Dictionary<Guid,Guid> GroupOwners {get;set;}=[];
    public List<string> AccessFolders {get;set;}=[];
    public bool InternetEnabled {get;set;}=true;
    public bool InternetRelayOnly {get;set;}
    public List<CollabIceServer> IceServers {get;set;}=[];
}
public sealed record CollabIceServer(string Url,string? Username=null,string? Credential=null);
public sealed record CollabMirrorBinding(Guid CollectionId,Guid PeerId);
public sealed record CollabPairRequest(Guid SharedId,CollabInvitation Invitation);
public sealed record CollabPersonalTags(bool? Club=null,bool? Extended=null,bool? Intro=null,bool? Trash=null,string? Genre=null,string? SubGenre=null,string? Comment=null,int? Rating=null,string[]? Lists=null,string? Review=null,bool? Banger=null,double? Bpm=null,string? Comment2=null,bool? Chill=null,bool? Ok=null,bool? Melodic=null,bool? Abriss=null,bool? Kinky=null,[property:System.Text.Json.Serialization.JsonPropertyName("goodvibes")] bool? GoodVibes=null,bool? Depressed=null,[property:System.Text.Json.Serialization.JsonPropertyName("remixbootleg")] bool? RemixBootleg=null,bool? Party=null,bool? Classic=null,bool? Dark=null,bool? Uplifting=null,bool? Oldschool=null,bool? Love=null,bool? Sadlove=null,bool? Funny=null,bool? Custom1=null,bool? Custom2=null,bool? Custom3=null,bool? Custom4=null,bool? Custom5=null,bool? Custom6=null,bool? Happylove=null,bool? Remixrap=null,bool? Remixmetal=null,bool? Remixpop=null,bool? Remixothers=null,bool? Remixschlager=null);
public sealed record CollabReview(long RootId,Guid AuthorId,string Author,long TrackId,CollabPersonalTags Tags,DateTime UpdatedUtc);
public sealed record CollabActivity(Guid Id,long RootId,Guid AuthorId,string Author,long TrackId,string Kind,string Text,DateTime AtUtc,string Title="",string Artist="",int? Rating=null);
public sealed record CollabActivityPost(long TrackId,string Kind,string Text);
public sealed record CollabReviewPage(CollabReview[] Reviews,int Total,string? Revision=null,bool Unchanged=false);
