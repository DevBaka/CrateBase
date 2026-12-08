namespace Cratebase.Core.Models;
/// <summary>Read-only musical features. Contains no audio, source paths or DJ planning.</summary>
public sealed record AudioVisualFrame(double PositionMs,double Bass,double Mid,double High,double Level,double[] Spectrum){
 public static AudioVisualFrame Silent {get;}=new(0,0,0,0,0,new double[48]);
}
