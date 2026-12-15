using Cratebase.Core.Models;
internal static class RadioSelectionChecks
{
 public static void Run(){
  var preferences=System.Text.Json.JsonSerializer.Deserialize<ShufflePreferences>("{}")!;
  foreach(var label in new[]{"Save Me (Acapella)","A Cappella", "A-Capella", "Accapella", "ACAPELLAS/artist.wav", "Instrumental Mix", "Music/Instrumentals/Track.wav"}){
   var part=new Track{Title=label,RelativePath=label,DurationMs=180000};
   Check(!preferences.Matches(part),"Automatic selection excludes labeled isolated audio: "+label);
   Check((preferences with{ExcludeAcapellaInstrumental=false}).Matches(part),"Explicit opt-out allows labeled isolated audio: "+label);
  }
  Check(preferences.Matches(new(){Title="Extended Mix",RelativePath="Techno/normal.wav",DurationMs=180000}),"Normal extended instrumental dance music is retained without an isolated-version label");
  Check(preferences.Matches(new(){Title="Instrumentality",RelativePath="x.wav",DurationMs=180000}),"Unrelated title substrings are not excluded");

  var a=new Track{Id=1,LibraryRootId=1,RelativePath="a.mp3",Artist="Jan Hegenberg",Title="Die Horde rennt",DurationMs=240000,GenreRaw="Rock"};
  var copy=new Track{Id=9,LibraryRootId=2,RelativePath="copy.flac",Artist=a.Artist,Title=a.Title,DurationMs=240500,GenreRaw="Rock"};
  var other=new Track{Id=2,Artist="Different",Title="Next",DurationMs=250000,GenreRaw="Techno"};
  Check(RadioSelectionPolicy.RecentlyPlayed(new[]{a,other},copy),"An intervening track does not allow the same recording from another library to repeat");
  Check(!RadioSelectionPolicy.RecentlyPlayed(new[]{a,other},copy,1),"A genuinely exhausted small source can reuse an older recording while protecting the most recent one");
  Check(RadioSelectionPolicy.RecentlyPlayed(new[]{a,other},other,1),"The currently audible recording remains protected even at minimum source size");
  var unknown=new Track{Id=3,Title="Jan Hegenberg - Die Horde rennt",Artist="Unbekannt",DurationMs=240000};
  var unknownCopy=new Track{Id=4,Title=unknown.Title,Artist="Unbekannt",DurationMs=240300};
  Check(PlaybackIdentity.Same(unknown,unknownCopy),"Artist-title download metadata remains a recording identity across copied files");
  Check(!PlaybackIdentity.Same(new(){Id=5,Title="Intro",DurationMs=30000},new(){Id=6,Title="Intro",DurationMs=30000}),"Generic unknown-artist titles do not incorrectly merge different recordings");
  var current=new Track{GenreRaw="Techno"};var same=new Track{GenreRaw="Techno (Peak Time / Driving)"};var rock=new Track{GenreRaw="Rock"};
  Check(RadioSelectionPolicy.GenrePriority(current,same)<RadioSelectionPolicy.GenrePriority(current,rock),"A compatible genre is ranked ahead of an unrelated genre independently of small BPM/key cost differences");
 }
 private static void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS: "+label);}
}
