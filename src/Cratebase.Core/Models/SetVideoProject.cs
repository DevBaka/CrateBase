namespace Cratebase.Core.Models;

public sealed class SetVideoProject
{
    public string Video {get;set;}="";
    public string CleanAudio {get;set;}="";
    public string MicrophoneReference {get;set;}="";
    public double MicrophoneOffset {get;set;}
    public double CleanAudioOffset {get;set;}
    public double TrimStart {get;set;}
    public double TrimEnd {get;set;}
    public double FadeIn {get;set;}=2;
    public double FadeOut {get;set;}=3;
    public bool FadeAudio {get;set;}
    public bool ShowTracks {get;set;}=true;
    public double TrackX {get;set;}=5;
    public double TrackY {get;set;}=85;
    public int FontSize {get;set;}=32;
    public string Font {get;set;}="Arial";
    public double EndCardSeconds {get;set;}=20;
    public string EndCardText {get;set;}="Danke fürs Zuhören!\nMehr Sets auf meinem Kanal";
    public bool Subscribe {get;set;}=true;
    public double SubscribeAt {get;set;}=30;
    public string SubscribeText {get;set;}="Gefällt dir das Set? Abonnieren!";
    public List<SetVideoTrack> Tracks {get;set;}=[];
    public List<SetVideoBubble> Bubbles {get;set;}=[];
}
public sealed class SetVideoTrack
{
    public bool Include {get;set;}=true;
    public double Start {get;set;}
    public double End {get;set;}
    public string Artist {get;set;}="";
    public string Title {get;set;}="";
    public string OriginalTitle {get;set;}="";
    public string OriginalArtist {get;set;}="";
}
public sealed class SetVideoBubble
{
    public bool Include {get;set;}=true;
    public double Start {get;set;}
    public double End {get;set;}
    public string Text {get;set;}="";
    public double X {get;set;}=65;
    public double Y {get;set;}=20;
    public string Style {get;set;}="Hell";
    public string Evidence {get;set;}="Manuell";
}
