using Cratebase.Analysis;
internal static class BeatPairChecks
{
    public static void Run()
    {
        StemEnergyWindow Pulses(double bpm,double phase,double drift=0)
        {
            const int length=12000;var low=new double[length];var attack=new double[length];var beat=60000/bpm;
            for(var i=0;i<length;i++){var t=i*5.0;var age=((t-phase-drift*t/60000)%beat+beat)%beat;low[i]=age<100?Math.Exp(-age/35):0;attack[i]=age<30?Math.Exp(-age/5):0;}
            return new(0,250,Enumerable.Range(0,240).Select(_=>new[]{.2,.1,.1,0.0}).ToArray(),0,5,low,attack);
        }
        var a=Pulses(120,137);
        foreach(var offset in new[]{0,100,250})
        {
            var b=Pulses(120,137+offset);var fit=BeatPairAlignment.Analyze(a,b,1000,58000,1000,1,120);
            if(!fit.Reliable||Math.Abs(Math.Abs(fit.OffsetMs)-offset)>8)throw new Exception($"Relative kick offset was not detected: expected {offset}, got {fit}");
            var corrected=BeatPairAlignment.Analyze(a,b,1000,58000,1000+fit.OffsetMs,1,120);
            if(!corrected.Reliable||Math.Abs(corrected.OffsetMs)>8)throw new Exception("Pair correction failed: "+corrected);
        }
        Console.WriteLine("PASS: Regular but mutually shifted decks, including a half-beat error, are detected and aligned directly");
        var moving=BeatPairAlignment.Analyze(a,Pulses(120,237,100),1000,58000,1000,1,120);
        if(moving.Reliable)throw new Exception("Drifting pair was incorrectly accepted: "+moving);
        Console.WriteLine("PASS: Relative drift across the overlap is rejected despite independently regular kick trains");
        var faster=Pulses(122,237);var tempo=120d/122;var initial=BeatPairAlignment.Analyze(a,faster,1000,58000,1000,tempo,120);
        var final=BeatPairAlignment.Analyze(a,faster,1000,58000,1000+initial.OffsetMs*tempo,tempo,120);
        if(!initial.Reliable||!final.Reliable||Math.Abs(final.OffsetMs)>8)throw new Exception("Tempo-mapped pair verification failed: "+final);
        Console.WriteLine("PASS: Pair comparison uses the rendered tempo mapping rather than raw source positions");
        var slip=Pulses(120,137);
        for(var i=0;i<slip.DrumEnvelope!.Length;i++)
        {
            var t=i*5.0;if(t<19000||t>=27000)continue;
            var age=((t-237)%500+500)%500;
            slip.DrumEnvelope[i]=age<100?Math.Exp(-age/35):0;
            slip.DrumAttack![i]=age<30?Math.Exp(-age/5):0;
        }
        if(BeatPairAlignment.Analyze(a,slip,1000,58000,1000,1,120).Reliable)throw new Exception("A temporary eight-second phase slip was missed between the three former checkpoints");
        Console.WriteLine("PASS: Temporary phase slips between start/middle/end are rejected");
    }
}
