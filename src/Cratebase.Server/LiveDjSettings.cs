using Cratebase.Core.Models;
namespace Cratebase.Server;
public sealed record LiveDjSettings(SetEnergyFlow EnergyFlow=SetEnergyFlow.Balanced,int CycleMinutes=60,bool ReviewWarnings=false,bool UseLocalAi=false,string Brief="",bool StemAnalysis=false,int OverlapBars=0,bool Autonomous=true)
{
    public bool RunsAutonomously=>Autonomous&&!ReviewWarnings;
    public void Validate(){if(!Enum.IsDefined(EnergyFlow)||CycleMinutes is <10 or >720||Brief?.Length>1000||OverlapBars is not(0 or 8 or 16 or 32))throw new ArgumentException("DJ-Regeln ungültig: Zyklus 10–720 Minuten, Text höchstens 1000 Zeichen, Überlappung Auto/8/16/32 Takte.");}
}
