using Cratebase.Analysis;
internal static class ElasticKickChecks
{
    public static void Run(){
        (StemEnergyWindow,TrackRhythm) Make(bool wobble,bool gap=false,bool jump=false){
            var times=Enumerable.Range(0,120).Select(i=>100+i*500+(wobble?35*Math.Sin(i*.2):0)+(jump&&i>=60?100:0)).ToArray();var low=new double[12000];var attack=new double[12000];
            foreach(var time in times.Where((_,i)=>!gap||i<40||i>52)){var at=(int)Math.Round(time/5);for(var n=0;n<20&&at+n<low.Length;n++){low[at+n]+=Math.Exp(-n/7d);attack[at+n]+=Math.Exp(-n/1.5);}}
            var beats=times.Select(t=>Math.Round(t/20)*20).ToArray();var downs=beats.Where((_,i)=>i%4==0).ToArray();return(new(0,250,Enumerable.Range(0,240).Select(_=>new[]{.2,.2,.01,0d}).ToArray(),0,5,low,attack),new(1,"fixture","cpu",beats,downs,beats.Select(_=>.9).ToArray(),downs.Select(_=>.9).ToArray(),60000,0));
        }
        var(a,ra)=Make(false);var(b,rb)=Make(true);var map=ElasticKickMap.Analyze(a,b,ra,rb,120,120,100,58100,100);
        if(map==null||map.Anchors.Length<110||map.DriftMs<50)throw new Exception("Variable kick spacing was not mapped");
        foreach(var p in map.Anchors){var index=(int)Math.Round(p.TargetMs/500);var expected=100+index*500+35*Math.Sin(index*.2);if(Math.Abs(map.IncomingMs+p.SourceMs-expected)>6)throw new Exception("Map did not follow actual kick attacks");}
        var(g,rg)=Make(true,true);if(ElasticKickMap.Analyze(a,g,ra,rg,120,120,100,58100,100)!=null)throw new Exception("Unobserved long break was treated as verified kicks");
        var(j,rj)=Make(false,false,true);if(ElasticKickMap.Analyze(a,j,ra,rj,120,120,100,58100,100)!=null)throw new Exception("Abrupt beat displacement was approved");
        Console.WriteLine("PASS: Actual local kick spacing follows a 70-ms tempo wobble; long gaps and sudden slips remain rejected.");
    }
}
