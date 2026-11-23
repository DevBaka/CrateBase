using Cratebase.Analysis;
internal static class PlaylistDownloadChecks
{
    public static void Run()
    {
        var selection=ListeningDownload.ParseSelection("""
        {"title":"Test playlist","entries":[
          {"url":"https://www.youtube.com/watch?v=FXPls_c3xrk"},
          {"url":"https://www.youtube.com/watch?v=FXPls_c3xrk"},
          {"url":"http://localhost/private"},
          null,
          {"ie_key":"Youtube","id":"yTpwP_jiOMo"}]}
        """,10);
        if(selection.Urls.Length!=2||!selection.Urls[0].Contains("FXPls_c3xrk")||!selection.Urls[1].Contains("yTpwP_jiOMo"))throw new Exception("Playlist order, deduplication or URL boundary failed");
        if(ListeningDownload.ParseSelection("""{"entries":[{"url":"https://youtu.be/FXPls_c3xrk"},{"url":"https://youtu.be/yTpwP_jiOMo"}]}""",1).Urls.Length!=1)throw new Exception("Playlist limit ignored");
        foreach(var limit in new[]{0,201})try{ListeningDownload.ParseSelection("{}",limit);throw new Exception("Invalid playlist limit accepted");}catch(ArgumentException){}
        Console.WriteLine("PASS: Playlist preserves order, removes duplicate entries, skips unavailable/unsafe entries and enforces its chosen limit.");
    }
}
