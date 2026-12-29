namespace Cratebase.App.Desktop.Views;
public sealed partial class WorkspaceWindow
{
    private MusicDiscoveryWindow? discoveryWindow;
    private Task ShowMusicDiscoveryAsync()
    {
        if(_server==null)throw new InvalidOperationException("Musikserver nicht verfügbar.");
        if(discoveryWindow!=null){discoveryWindow.Activate();return Task.CompletedTask;}
        discoveryWindow=new(_server,_state);discoveryWindow.Closed+=(_,_)=>discoveryWindow=null;discoveryWindow.Show(this);return Task.CompletedTask;
    }
}
