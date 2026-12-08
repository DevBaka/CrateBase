namespace Cratebase.Analysis;
/// <summary>One decoded-sample origin for cues, analysis, rendering and shared playback.</summary>
public static class AudioSampleClock{
 public const int Rate=44100;
 public const string BaseFilter="aresample=44100,asetpts=PTS-STARTPTS";
 public static string Slice(double fromMs,double toMs){
  if(!double.IsFinite(fromMs)||!double.IsFinite(toMs)||fromMs<0||toMs<=fromMs)throw new ArgumentException("Ungültiger Audioausschnitt.");
  var first=(long)Math.Round(fromMs*Rate/1000);var last=Math.Max(first+1,(long)Math.Round(toMs*Rate/1000));
  return BaseFilter+$",atrim=start_sample={first}:end_sample={last},asetpts=PTS-STARTPTS";
 }
 public static string From(double fromMs){if(!double.IsFinite(fromMs)||fromMs<0)throw new ArgumentException("Ungültiger Audiostart.");return BaseFilter+$",atrim=start_sample={(long)Math.Round(fromMs*Rate/1000)},asetpts=PTS-STARTPTS";}
}
