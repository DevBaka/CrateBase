using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
namespace Cratebase.App.Desktop.Services;

/// <summary>Per-user invitation links; an already running app receives them over a local user-only pipe.</summary>
internal sealed class CollabLinkActivation:IDisposable
{
    private readonly CancellationTokenSource stop=new();private readonly Task listener;
    private static string PipeName=>"Cratebase-Link-"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Environment.UserName+"|"+(Environment.GetEnvironmentVariable("CRATEBASE_DATA_DIR")??"default"))))[..20];
    public static string? Invitation(string[] args)=>args.FirstOrDefault(a=>a.StartsWith("cratebase://join/",StringComparison.OrdinalIgnoreCase)&&a.Length<=32768);
    public static bool Forward(string[] args)
    {
        var link=Invitation(args);if(link==null||!OperatingSystem.IsWindows())return false;
        try
        {
            using var pipe=new NamedPipeClientStream(".",PipeName,PipeDirection.Out,PipeOptions.CurrentUserOnly);pipe.Connect(300);
            var bytes=Encoding.UTF8.GetBytes(link);pipe.Write(BitConverter.GetBytes(bytes.Length));pipe.Write(bytes);pipe.Flush();return true;
        }
        catch(Exception ex) when(ex is IOException or TimeoutException or UnauthorizedAccessException){return false;}
    }
    public static void Register()
    {
        if(!OperatingSystem.IsWindows()||Environment.GetEnvironmentVariable("CRATEBASE_DATA_DIR")!=null||Environment.ProcessPath is not {} executable||!Path.GetFileName(executable).Equals("Cratebase.App.Desktop.exe",StringComparison.OrdinalIgnoreCase))return;
        try
        {
            using var key=Registry.CurrentUser.CreateSubKey(@"Software\Classes\cratebase");key.SetValue("","URL:Cratebase invitation");key.SetValue("URL Protocol","");
            using var command=key.CreateSubKey(@"shell\open\command");command.SetValue("","\""+executable+"\" \"%1\"");
        }
        catch(Exception ex) when(ex is UnauthorizedAccessException or System.Security.SecurityException){}
    }
    public CollabLinkActivation(Action<string> received)
    {
        listener=Task.Run(async()=>
        {
            if(!OperatingSystem.IsWindows())return;
            while(!stop.IsCancellationRequested)
            {
                try
                {
                    using var pipe=new NamedPipeServerStream(PipeName,PipeDirection.In,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
                    await pipe.WaitForConnectionAsync(stop.Token);var header=new byte[4];await pipe.ReadExactlyAsync(header,stop.Token);var size=BitConverter.ToInt32(header);
                    if(size is <1 or >32768)continue;var body=new byte[size];await pipe.ReadExactlyAsync(body,stop.Token);var link=Encoding.UTF8.GetString(body);
                    if(Invitation([link])!=null)received(link);
                }
                catch(Exception ex) when(ex is IOException or OperationCanceledException or UnauthorizedAccessException)
                {if(!stop.IsCancellationRequested)try{await Task.Delay(500,stop.Token);}catch(OperationCanceledException){}}
            }
        });
    }
    public void Dispose(){stop.Cancel();}
}
