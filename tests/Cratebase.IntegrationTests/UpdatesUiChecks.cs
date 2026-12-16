using System.Net;
using System.Reflection;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Cratebase.App.Desktop.Views;
using Cratebase.Data;

internal static class UpdatesUiChecks
{
    public static void Run(WorkspaceWindow window,WorkspaceStateStore state)
    {
        state.WriteAsync("update-channel-v1","main").GetAwaiter().GetResult();
        using var handler=new Handler();using var client=new HttpClient(handler);
        var open=(Task)typeof(WorkspaceWindow).GetMethod("UpdatesDialogCoreAsync",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,[client])!;
        Window? dialog=null;Until(()=>{dialog=window.OwnedWindows.FirstOrDefault(w=>w.Title=="Cratebase · Updates");return dialog!=null;});
        Button Find(string name)=>dialog!.GetLogicalDescendants().OfType<Button>().Distinct().Single(b=>b.Name==name);
        var check=Find("CheckGitHubUpdate");var download=Find("DownloadGitHubUpdate");
        check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Until(()=>check.IsEnabled&&download.IsEnabled);
        Check(download.IsEnabled,"An available exact-commit package enables the actual desktop download button");
        download.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Until(()=>handler.Downloads==1&&check.IsEnabled&&download.IsEnabled);
        Check(download.Content?.ToString()=="Download erneut versuchen","Failed downloads restore an enabled retry button without another metadata check");
        handler.Pending=true;check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Until(()=>check.IsEnabled);
        Check(!download.IsEnabled,"A commit without a built package cannot download an unrelated release");
        handler.Pending=false;check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Until(()=>check.IsEnabled&&download.IsEnabled);
        Check(download.IsEnabled,"The button becomes available when the pending commit package is published");
        dialog!.Close();Until(()=>open.IsCompleted);open.GetAwaiter().GetResult();
    }
    private sealed class Handler:HttpMessageHandler
    {
        public bool Pending;public int Downloads;private readonly string sha=new('c',40);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            object payload;
            if(request.RequestUri!.Host!="api.github.com"){Downloads++;return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));}
            if(request.RequestUri.AbsolutePath.EndsWith("/commits/main"))payload=new{sha,commit=new{message="UI fixture"}};
            else if(request.RequestUri.AbsolutePath.Contains("/actions/workflows/"))payload=new{workflow_runs=new[]{new{head_sha=sha,status="in_progress",conclusion=(string?)null,html_url="https://github.com/DevBaka/CrateBase/actions/runs/123"}}};
            else if(Pending)return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            else payload=new{draft=false,prerelease=true,tag_name="main-"+sha,target_commitish=sha,body="Ready",assets=new[]{new{name="Cratebase-Windows-20261216-080000.zip",browser_download_url="https://github.com/DevBaka/CrateBase/releases/download/main-"+sha+"/Cratebase-Windows-20261216-080000.zip",size=1,digest="sha256:"+new string('a',64)}}};
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(payload))});
        }
    }
    private static void Until(Func<bool> condition){var end=DateTime.UtcNow.AddSeconds(12);while(!condition()){Dispatcher.UIThread.RunJobs();if(DateTime.UtcNow>end)throw new TimeoutException("Update dialog");Thread.Sleep(5);}Dispatcher.UIThread.RunJobs();}
    private static void Check(bool value,string text){if(!value)throw new Exception(text);Console.WriteLine("PASS: "+text);}
}
