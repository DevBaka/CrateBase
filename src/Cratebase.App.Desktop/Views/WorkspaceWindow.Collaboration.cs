using Avalonia.Controls;
using Cratebase.Core.Models;
namespace Cratebase.App.Desktop.Views;

public sealed partial class WorkspaceWindow
{
    private CollaborationWindow? _collaborationDialog;
    public async Task OpenCollabInvitationAsync(string link)
    {
        await Safe(async()=>
        {
            var invitation=Cratebase.Server.CollabPairing.Decode(link);while(_restoring&&!_closing)await Task.Delay(50);if(_closing)return;
            if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;Activate();
            if(invitation.PcSetup){await OpenConnectionSetupAsync(link);return;}
            if(_collaborationDialog!=null){_collaborationDialog.SetInvitation(link);_collaborationDialog.Activate();return;}
            await CollaborationDialogAsync(link);
        });
    }
    private async Task CollaborationDialogAsync()=>await CollaborationDialogAsync(null);
    private async Task CollaborationDialogAsync(string? invitation)
    {
        if(_server?.Collaboration is not {} collaboration){Status("Collab-Verwaltung ist in dieser Sitzung nicht verfügbar.");return;}
        var window=new CollaborationWindow(collaboration,_tracks,_roots,_playlists,
            ()=>_tables[_active].SelectedItems.OfType<Track>().ToArray(),
            async()=>{await ReloadBrowsers();await RefreshLists();},
            ()=>_player.PauseCommand.Execute(null),()=>_server.IsRunning,
            settings=>_server.ConfigureRelayAsync(settings),()=>_server.RelayStatus,
            token=>_server.PrepareSharingAsync(token),()=>_server.StopSharingAsync(),()=>_serverSettings.WebPublicAddress,()=>_serverSettings.WebAllowHttp,OpenConnectionSetupAsync,(peer,ct)=>Uri.TryCreate(peer.Address,UriKind.Absolute,out var route)&&route.Scheme is "http" or "https"&&route.AbsolutePath=="/"?_server.UseReachableHostAsync(peer,ct):_server.PrepareSharingAsync(ct));
        _collaborationDialog=window;if(invitation!=null)window.SetInvitation(invitation);
        var closed=new TaskCompletionSource();window.Closed+=(_,_)=>closed.TrySetResult();try{window.Show(this);await closed.Task;}finally{_collaborationDialog=null;}
    }
}
