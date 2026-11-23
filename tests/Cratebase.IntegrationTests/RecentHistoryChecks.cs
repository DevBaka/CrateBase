using Cratebase.Import;

internal static class RecentHistoryChecks
{
    public static void Run()
    {
        var dir=Path.Combine(Path.GetTempPath(),"Cratebase-recent-history-"+Guid.NewGuid().ToString("N"));var one=Path.Combine(dir,"Traktor 4.5.1","History");var two=Path.Combine(dir,"Traktor Cratebase","History");Directory.CreateDirectory(one);Directory.CreateDirectory(two);
        var date=new DateTime(2026,11,15,12,0,0,DateTimeKind.Utc);
        for(var i=0;i<25;i++){var file=Path.Combine(one,$"history_{date.AddDays(-i):yyyy'y'MM'm'dd'd'}_12h00m00s.nml");File.WriteAllText(file,"fixture "+i);File.SetLastWriteTimeUtc(file,date.AddDays(-i));}
        var original=Directory.GetFiles(one).OrderByDescending(File.GetLastWriteTimeUtc).First();var copy=Path.Combine(two,Path.GetFileName(original));File.Copy(original,copy);File.SetLastWriteTimeUtc(copy,date);
        var found=RecentTraktorHistories.Find([one,two,Path.Combine(dir,"missing")],10,"2026-11-12_FrontMain.mp4");
        Check(found.Count==10&&found[0].SessionDate==new DateOnly(2026,11,12),"Latest ten unique histories are ranked by the recording's filename date");
        Check(found.Count(r=>r.SessionDate==new DateOnly(2026,11,15))==1,"Identical copies across Traktor versions are collapsed");
        Check(RecentTraktorHistories.Find([one,two],20,null).Count==20,"Twenty recent sessions can be selected without a recording");
        Check(RecentTraktorHistories.NameDate("history_2026y10m31d_02h33m30s.nml")==new DateOnly(2026,10,31)&&RecentTraktorHistories.NameDate("2026-10-25_FrontMain.mp4")==new DateOnly(2026,10,25),"Traktor history and stream-recording filename dates parse consistently");
        Check(RecentTraktorHistories.NameDate("HISTORY10261025.nml")==null,"Ambiguous legacy history names are not assigned a guessed date");
        using var cancel=new CancellationTokenSource();cancel.Cancel();try{RecentTraktorHistories.Find([one],20,null,cancel.Token);throw new Exception("Cancellation ignored");}catch(OperationCanceledException){}
        Check(File.ReadAllText(original)==File.ReadAllText(copy),"History discovery leaves source files unchanged");
        var actual=RecentTraktorHistories.Find(HistorySessionCatalog.DefaultFolders(),20,null);var readable=0;
        foreach(var item in actual){try{TraktorHistoryReader.Read(item.Path);readable++;}catch(Exception ex){Console.WriteLine("History not readable: "+item.Name+" · "+ex.Message);}}
        Console.WriteLine($"Recent-history checks passed. Local discovery: {actual.Count} sessions; {readable} readable. Fixture: {dir}");
    }
    private static void Check(bool condition,string message){if(!condition)throw new Exception(message);Console.WriteLine("PASS: "+message);}
}
