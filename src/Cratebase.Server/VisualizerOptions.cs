namespace Cratebase.Server;
public sealed record VisualRect(double X,double Y,double Width,double Height){public void Validate(){if(new[]{X,Y,Width,Height}.Any(v=>!double.IsFinite(v))||X<0||Y<0||Width<=0||Height<=0||X+Width>1||Y+Height>1)throw new ArgumentException("Elemente müssen innerhalb der Ausgabe liegen.");}}
public sealed record VisualizerOptions {
 public string Effect {get;init;}="mesh";public string Palette {get;init;}="teal";public string? Mode {get;init;}
 public double Motion {get;init;}=.25;public double Brightness {get;init;}=.4;public double Reaction {get;init;}=.35;
 public bool ReducedMotion {get;init;}=false;public bool Static {get;init;}=false;public bool Transparent {get;init;}=true;public int Fps {get;init;}=60;
 public bool ShowTitle {get;init;}=true;public bool ShowWave {get;init;}=true;public bool ChatMask {get;init;}=true;
 public VisualRect Title {get;init;}=new(.28,.84,.68,.055);public VisualRect Wave {get;init;}=new(.28,.91,.68,.065);public VisualRect Mask {get;init;}=new(.01,.65,.25,.34);
 public bool Desktop {get;init;}=true;public long? RoomRoot {get;init;}
 public string TwitchChannel {get;init;}="";public bool ShowTwitchChat {get;init;}=true;public bool EmoteWall {get;init;}=false;public bool AnimateEmotes {get;init;}=true;
 public bool Bttv {get;init;}=true;public bool Ffz {get;init;}=true;public bool SevenTv {get;init;}=true;public string WallArea {get;init;}="mask";public double WallSize {get;init;}=.4;public double WallDensity {get;init;}=.45;
 public string WowTheme {get;init;}="frost";public double WowDim {get;init;}=.18;public double WowEdge {get;init;}=.45;public double WowBandY {get;init;}=.46;public double WowHeaderHeight {get;init;}=.18;public double WowChatFx {get;init;}=.55;public double WowChatFont {get;init;}=18;
 public bool WowBand {get;init;}=true;public bool WowVortex {get;init;}=true;public bool ChatEdge {get;init;}=true;public bool MinimapVisualizer {get;init;}=true;public bool MinimapFragments {get;init;}=true;public VisualRect Minimap {get;init;}=new(.855,.018,.135,.24);
 public bool WowShowLabel {get;init;}=false;public string WowLabel {get;init;}="";
 public void Validate(){if(WowLabel==null||WowLabel.Length>100||Effect is not("blackhole" or "nebula" or "spectrum" or "mesh" or "tunnel")||Mode is not(null or "visualizer" or "wow" or "overlay")||WowTheme is not("frost" or "plain")||!double.IsFinite(WowChatFont)||WowChatFont<11||WowChatFont>30||Palette is not("teal" or "violet" or "amber" or "forest")||WallArea is not("mask" or "screen")||!System.Text.RegularExpressions.Regex.IsMatch(TwitchChannel,"^[a-z0-9_]{0,25}$")||Fps is not(30 or 60)||new[]{Motion,Brightness,Reaction,WallSize,WallDensity,WowDim,WowEdge,WowBandY,WowHeaderHeight,WowChatFx}.Any(v=>!double.IsFinite(v)||v<0||v>1))throw new ArgumentException("Ungültige Visualizer-Einstellung.");Title.Validate();Wave.Validate();Mask.Validate();Minimap.Validate();}
}
