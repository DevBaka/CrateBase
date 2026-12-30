namespace Cratebase.App.Desktop.Views;
public sealed partial class WorkspaceWindow
{
    private ConnectionSetupWindow? connectionSetupWindow;
    private Task OpenConnectionSetupAsync()=>OpenConnectionSetupAsync(null);
    private Task OpenConnectionSetupAsync(string? invitation)
    {
        if(_server==null)throw new InvalidOperationException("Verbindungsverwaltung nicht verfügbar.");
        if(connectionSetupWindow!=null){if(invitation!=null)connectionSetupWindow.SetInvitation(invitation);connectionSetupWindow.Activate();return Task.CompletedTask;}
        connectionSetupWindow=new(_server,_serverSettings.WebPublicAddress,settings=>_serverSettings=settings,async()=>await RefreshRemoteBrowsers());
        if(invitation!=null)connectionSetupWindow.SetInvitation(invitation);
        connectionSetupWindow.Closed+=(_,_)=>connectionSetupWindow=null;connectionSetupWindow.Show(this);return Task.CompletedTask;
    }
}
