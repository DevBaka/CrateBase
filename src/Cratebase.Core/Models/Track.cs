namespace Cratebase.Core.Models;

/// <summary>
/// Ein einzelner Track in der Bibliothek. Entspricht der `track`-Tabelle
/// (siehe ARCHITECTURE.md Abschnitt 2.2 – für dieses MVP auf die Felder
/// reduziert, die Scan/Player/Import tatsächlich brauchen; BPM/Key/Rating
/// sind schon vorgesehen, da Tag-Editor und Smart Playlists sie später
/// direkt nutzen).
/// </summary>
public sealed class Track : System.ComponentModel.INotifyPropertyChanged
{
    private bool _clubReady;
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    public bool ClubReady { get => _clubReady; set { if (_clubReady == value) return; _clubReady=value; PropertyChanged?.Invoke(this,new(nameof(ClubReady))); } }
    private bool _extended,_intro;
    public bool Extended { get=>_extended;set { if(_extended==value)return;_extended=value;PropertyChanged?.Invoke(this,new(nameof(Extended))); } }
    public bool Intro { get=>_intro;set { if(_intro==value)return;_intro=value;PropertyChanged?.Invoke(this,new(nameof(Intro))); } }
    private bool _trash;
    public bool Trash { get=>_trash;set { if(_trash==value)return;_trash=value;PropertyChanged?.Invoke(this,new(nameof(Trash))); } }
    private bool _ok;
    public bool Ok { get=>_ok;set { if(_ok==value)return;_ok=value;PropertyChanged?.Invoke(this,new(nameof(Ok))); } }
    private bool _melodic;
    public bool Melodic { get=>_melodic;set { if(_melodic==value)return;_melodic=value;PropertyChanged?.Invoke(this,new(nameof(Melodic))); } }
    private bool _abriss;
    public bool Abriss { get=>_abriss;set { if(_abriss==value)return;_abriss=value;PropertyChanged?.Invoke(this,new(nameof(Abriss))); } }
    private bool _kinky;
    public bool Kinky { get=>_kinky;set { if(_kinky==value)return;_kinky=value;PropertyChanged?.Invoke(this,new(nameof(Kinky))); } }
    private bool _goodvibes;
    public bool GoodVibes { get=>_goodvibes;set { if(_goodvibes==value)return;_goodvibes=value;PropertyChanged?.Invoke(this,new(nameof(GoodVibes))); } }
    private bool _depressed;
    public bool Depressed { get=>_depressed;set { if(_depressed==value)return;_depressed=value;PropertyChanged?.Invoke(this,new(nameof(Depressed))); } }
    private bool _remixbootleg;
    public bool RemixBootleg { get=>_remixbootleg;set { if(_remixbootleg==value)return;_remixbootleg=value;PropertyChanged?.Invoke(this,new(nameof(RemixBootleg))); } }
    private bool _dark;
    public bool Dark { get=>_dark;set { if(_dark==value)return;_dark=value;PropertyChanged?.Invoke(this,new(nameof(Dark))); } }
    private bool _uplifting;
    public bool Uplifting { get=>_uplifting;set { if(_uplifting==value)return;_uplifting=value;PropertyChanged?.Invoke(this,new(nameof(Uplifting))); } }
    private bool _oldschool;
    public bool Oldschool { get=>_oldschool;set { if(_oldschool==value)return;_oldschool=value;PropertyChanged?.Invoke(this,new(nameof(Oldschool))); } }
    private bool _love;
    public bool Love { get=>_love;set { if(_love==value)return;_love=value;PropertyChanged?.Invoke(this,new(nameof(Love))); } }
    private bool _sadlove;
    public bool Sadlove { get=>_sadlove;set { if(_sadlove==value)return;_sadlove=value;PropertyChanged?.Invoke(this,new(nameof(Sadlove))); } }
    private bool _funny;
    public bool Funny { get=>_funny;set { if(_funny==value)return;_funny=value;PropertyChanged?.Invoke(this,new(nameof(Funny))); } }
    private bool _custom1;
    public bool Custom1 { get=>_custom1;set { if(_custom1==value)return;_custom1=value;PropertyChanged?.Invoke(this,new(nameof(Custom1))); } }
    private bool _custom2;
    public bool Custom2 { get=>_custom2;set { if(_custom2==value)return;_custom2=value;PropertyChanged?.Invoke(this,new(nameof(Custom2))); } }
    private bool _custom3;
    public bool Custom3 { get=>_custom3;set { if(_custom3==value)return;_custom3=value;PropertyChanged?.Invoke(this,new(nameof(Custom3))); } }
    private bool _custom4;
    public bool Custom4 { get=>_custom4;set { if(_custom4==value)return;_custom4=value;PropertyChanged?.Invoke(this,new(nameof(Custom4))); } }
    private bool _custom5;
    public bool Custom5 { get=>_custom5;set { if(_custom5==value)return;_custom5=value;PropertyChanged?.Invoke(this,new(nameof(Custom5))); } }
    private bool _custom6;
    public bool Custom6 { get=>_custom6;set { if(_custom6==value)return;_custom6=value;PropertyChanged?.Invoke(this,new(nameof(Custom6))); } }
    private bool _happylove;
    public bool Happylove { get=>_happylove;set { if(_happylove==value)return;_happylove=value;PropertyChanged?.Invoke(this,new(nameof(Happylove))); } }
    private bool _remixrap;
    public bool Remixrap { get=>_remixrap;set { if(_remixrap==value)return;_remixrap=value;PropertyChanged?.Invoke(this,new(nameof(Remixrap))); } }
    private bool _remixmetal;
    public bool Remixmetal { get=>_remixmetal;set { if(_remixmetal==value)return;_remixmetal=value;PropertyChanged?.Invoke(this,new(nameof(Remixmetal))); } }
    private bool _remixpop;
    public bool Remixpop { get=>_remixpop;set { if(_remixpop==value)return;_remixpop=value;PropertyChanged?.Invoke(this,new(nameof(Remixpop))); } }
    private bool _remixothers;
    public bool Remixothers { get=>_remixothers;set { if(_remixothers==value)return;_remixothers=value;PropertyChanged?.Invoke(this,new(nameof(Remixothers))); } }
    private bool _remixschlager;
    public bool Remixschlager { get=>_remixschlager;set { if(_remixschlager==value)return;_remixschlager=value;PropertyChanged?.Invoke(this,new(nameof(Remixschlager))); } }
    private bool _classic;
    public bool Classic { get=>_classic;set { if(_classic==value)return;_classic=value;PropertyChanged?.Invoke(this,new(nameof(Classic))); } }
    private bool _party;
    public bool Party { get=>_party;set { if(_party==value)return;_party=value;PropertyChanged?.Invoke(this,new(nameof(Party))); } }
    private bool _chill;
    public bool Chill { get=>_chill;set { if(_chill==value)return;_chill=value;PropertyChanged?.Invoke(this,new(nameof(Chill))); } }
    private bool _banger;
    public bool Banger { get=>_banger;set { if(_banger==value)return;_banger=value;PropertyChanged?.Invoke(this,new(nameof(Banger))); } }
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlySet<string> OwnTagFlags {get;set;}=new HashSet<string>();
    private IReadOnlyDictionary<string,string> _peerTagAuthors=new Dictionary<string,string>();
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyDictionary<string,string> PeerTagAuthors {get=>_peerTagAuthors;set{_peerTagAuthors=value;PropertyChanged?.Invoke(this,new(nameof(PeerTagAuthors)));}}
    private string _peerTrashNote="",_peerBangerNote="";
    public string PeerTrashNote {get=>_peerTrashNote;set{if(_peerTrashNote==value)return;_peerTrashNote=value;PropertyChanged?.Invoke(this,new(nameof(PeerTrashNote)));}}
    public string PeerBangerNote {get=>_peerBangerNote;set{if(_peerBangerNote==value)return;_peerBangerNote=value;PropertyChanged?.Invoke(this,new(nameof(PeerBangerNote)));}}
    private IReadOnlyDictionary<Guid,bool> _collectionMarks=new Dictionary<Guid,bool>();
    public IReadOnlyDictionary<Guid,bool> CollectionMarks {get=>_collectionMarks;set{_collectionMarks=value;PropertyChanged?.Invoke(this,new(nameof(CollectionMarks)));}}
    public string DisplayFormat=>Format.ToUpperInvariant();
    public string DisplayBitrate=>BitrateKbps is { } rate?$"{rate} kbps":"—";
    public double FileSizeMb=>FileSizeBytes/1_000_000.0;
    public long Id { get; set; }
    public long LibraryRootId { get; set; }

    /// <summary>Pfad relativ zum LibraryRoot, nicht absolut – der Root kann verschoben werden.</summary>
    public string RelativePath { get; set; } = string.Empty;

    public long FileSizeBytes { get; set; }
    public DateTime FileModifiedAtUtc { get; set; }
    public string Format { get; set; } = string.Empty;
    public string? ContentHash {get;set;}
    public int DurationMs { get; set; }
    public int? BitrateKbps { get; set; }
    public int? SampleRateHz { get; set; }
    public int? Channels { get; set; }

    public string? Title { get; set; }
    public string? Artist { get; set; }
    public string? Album { get; set; }
    public string? AlbumArtist { get; set; }
    public int? TrackNumber { get; set; }
    public int? Year { get; set; }
    public string? GenreRaw { get; set; }
    public string? SubGenre { get; set; }
    public string? Comment { get; set; }
    public string? Comment2 { get; set; }

    /// <summary>Freitext-Farbmarkierung (wie Rekordbox/Serato-Farbtags) - bewusst kein Enum/feste
    /// Palette, damit sie sich wie Genre/Kommentar per Autocomplete aus bereits benutzten Werten füllt.</summary>
    public string? ColorTag { get; set; }

    public double? Bpm { get; set; }
    public string? MusicalKey { get; set; }
    public int Rating { get; set; }
    public int PlayCount { get; set; }
    public DateTime? LastPlayedAtUtc { get; set; }

    public DateTime DateAddedUtc { get; set; }
    public DateTime DateModifiedUtc { get; set; }

    /// <summary>Gesetzt, sobald ein Rescan die Datei nicht mehr findet. Null = vorhanden.</summary>
    private DateTime? _missingSinceUtc;
    public DateTime? MissingSinceUtc
    {
        get=>_missingSinceUtc;
        set {if(_missingSinceUtc==value)return;_missingSinceUtc=value;PropertyChanged?.Invoke(this,new(nameof(MissingSinceUtc)));PropertyChanged?.Invoke(this,new(nameof(FileAvailability)));}
    }
    public string FileAvailability=>MissingSinceUtc.HasValue?"Datei nicht erreichbar":"";

    public TimeSpan Duration => TimeSpan.FromMilliseconds(DurationMs);

    /// <summary>Anzeigetitel mit Fallback auf den Dateinamen, falls kein Titel-Tag vorhanden ist.</summary>
    public string DisplayTitle => string.IsNullOrWhiteSpace(Title)
        ? System.IO.Path.GetFileNameWithoutExtension(RelativePath)
        : Title!;

    public string DisplayArtist => string.IsNullOrWhiteSpace(Artist) ? "Unbekannt" : Artist!;

    public string DisplayDuration => Duration.ToString(Duration.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss");

    /// <summary>True für vom Datei-Browser erzeugte Platzhalter (noch nicht gescannte Datei, Id nie
    /// vergeben) - echte, gespeicherte Tracks haben immer Id &gt; 0 (AUTOINCREMENT beginnt bei 1).</summary>
    public bool IsSynthetic => Id == 0;
}
