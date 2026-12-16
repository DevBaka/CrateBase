using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Threading;
using Cratebase.Server;

namespace Cratebase.App.Desktop.Views;

public sealed partial class WorkspaceWindow
{
    private readonly LibraryServer? _server;
    private ServerSettings _serverSettings=new();
    private string? _serverStartupError;
    private CancellationTokenSource? _remoteRefresh;
    private async Task InitializeServerAsync()
    {
        _serverSettings=JsonSerializer.Deserialize<ServerSettings>(await _state.ReadAsync("mobile-server-v1")??"{}")??new();
        var indexReport=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase","music-index-progress.json");
        if(File.Exists(indexReport)&&_serverSettings.ListeningDownloadFolder==Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),"Cratebase Downloads"))
        {try{using var info=JsonDocument.Parse(await File.ReadAllTextAsync(indexReport));if(info.RootElement.GetProperty("folder").GetString() is {} music&&Directory.Exists(music))_serverSettings.ListeningDownloadFolder=Path.Combine(music,"Cratebase Downloads");}catch(Exception ex) when(ex is IOException or System.Text.Json.JsonException){}}
        _serverSettings.CertificatePassword=Environment.GetEnvironmentVariable("CRATEBASE_TLS_PASSWORD")??"";
        if(_server?.Collaboration is {} taggedStore){await taggedStore.EnsureTaggedCollectionAsync(create:true);await ReloadBrowsers();}
        // Web/mobile startup must not depend on optional peer-to-peer initialization.
        if(_serverSettings.Enabled&&_server!=null)
        {
            try{
                await _server.StartAsync(_serverSettings);_serverStartupError=null;
                if(_server.Collaboration is {} listening){
                    listening.SetPublicPresence(await _state.ReadAsync("listening-public-v1")!="false");
                    if((_serverSettings.AllowHostRoomPlayback||await _state.ReadAsync("listening-shared-v1")=="true")&&await _state.ReadAsync("listening-shared-v1")!="false"&&(await _server.ReadAudioDevicesAsync()).SelectedId==null){
                        var pref=await DesktopAutomixPreference.ReadAsync(_state);
                        var rooms=await listening.ListeningRoomsAsync();
                        var room=rooms.FirstOrDefault(r=>r.RootId==pref.Root)??rooms.FirstOrDefault();
                        if(room!=null)await _server.SelectAudioDeviceAsync(new("desktop",room.RootId));
                    }
                }
            }
            catch(Exception ex){_serverStartupError="Serverstart fehlgeschlagen: "+ex.Message;Status(_serverStartupError);}
        }
        if(_server!=null&&!_server.IsRunning)try{await _server.EnsureNativeClientAsync();}catch(Exception ex){Status("Lokaler Hörraum-Client konnte nicht starten: "+ex.Message);}
        _server?.StartPeerSynchronization();
        if(_server?.Collaboration is {} collab&&(await collab.ReadAsync()).DirectSharingEnabled)
            try{await _server.PrepareSharingAsync();}catch(Exception ex){Status("Collab-Freigabe konnte nicht starten: "+ex.Message);}
        if(_serverStartupError!=null)Status(_serverStartupError);
        StartPeerBrowserRefresh();await RefreshRemoteBrowsers();
    }
    private void OnRemoteLibraryChanged(RemoteChange change)
    {
        Dispatcher.UIThread.Post(()=>
        {
            _remoteRefresh?.Cancel();var request=_remoteRefresh=new();
            _=Safe(async ()=>
            {
                try
                {
                    await Task.Delay(300,request.Token);
                    if(_closing)return;
                    // Queue objects survive list navigation; refresh the loaded track's flags explicitly.
                    if(_player.CurrentTrack is {} loaded&&await _tracks.GetByIdAsync(loaded.Id) is {} updated)
                    {loaded.ClubReady=updated.ClubReady;loaded.Extended=updated.Extended;loaded.Intro=updated.Intro;loaded.Trash=updated.Trash;loaded.Banger=updated.Banger;loaded.Chill=updated.Chill;loaded.Ok=updated.Ok;loaded.Melodic=updated.Melodic;loaded.Abriss=updated.Abriss;loaded.Kinky=updated.Kinky;loaded.GoodVibes=updated.GoodVibes;loaded.Depressed=updated.Depressed;loaded.RemixBootleg=updated.RemixBootleg;loaded.Party=updated.Party;loaded.Classic=updated.Classic;loaded.Dark=updated.Dark;loaded.Uplifting=updated.Uplifting;loaded.Oldschool=updated.Oldschool; loaded.Love=updated.Love; loaded.Sadlove=updated.Sadlove; loaded.Funny=updated.Funny; loaded.Custom1=updated.Custom1; loaded.Custom2=updated.Custom2; loaded.Custom3=updated.Custom3; loaded.Custom4=updated.Custom4; loaded.Custom5=updated.Custom5; loaded.Custom6=updated.Custom6; loaded.Happylove=updated.Happylove; loaded.Remixrap=updated.Remixrap; loaded.Remixmetal=updated.Remixmetal; loaded.Remixpop=updated.Remixpop; loaded.Remixothers=updated.Remixothers; loaded.Remixschlager=updated.Remixschlager;}
                    await ReloadBrowsers();await RefreshLists();await RefreshClub();Status("Änderungen aus Web, Handy oder Collab übernommen.");
                }
                catch(OperationCanceledException){}
                finally {if(ReferenceEquals(_remoteRefresh,request))_remoteRefresh=null;request.Dispose();}
            });
        });
    }
    private async Task StopServerAsync()
    {
        DisposeRemoteBrowsers();
        _remoteRefresh?.Cancel();
        if(_server!=null){_server.Changed-=OnRemoteLibraryChanged;await Safe(async()=>await _server.DisposeAsync());}
    }
    private async Task ServerDialogAsync()
    {
        if(_server==null){Status("Server ist in dieser Sitzung nicht verfügbar.");return;}
        var dialog=Dialog("Cratebase · Server & Weboberfläche",760,780);
        var panel=new StackPanel {Margin=new Thickness(22),Spacing=10};
        var status=new TextBlock{Text=_serverStartupError??_server.Address,Foreground=Accent,TextWrapping=TextWrapping.Wrap};panel.Children.Add(status);
        panel.Children.Add(new TextBlock{Text="Android-App: Server-Adresse und Zugriffsschlüssel eintragen. Für unterwegs HTTPS über ein PFX-Zertifikat oder einen Reverse Proxy verwenden. Bei Reverse Proxy bleibt der Server auf localhost.",TextWrapping=TextWrapping.Wrap});
        var lan=new CheckBox{Content="Im LAN / auf allen IPv4- und IPv6-Adressen lauschen",IsChecked=_serverSettings.AllowLan};panel.Children.Add(lan);
        var auto=new CheckBox{Content="Beim Start von Cratebase aktivieren",IsChecked=_serverSettings.Enabled};panel.Children.Add(auto);
        var port=new NumericUpDown{Minimum=1024,Maximum=65535,Value=_serverSettings.Port};panel.Children.Add(Label("PORT"));panel.Children.Add(port);
        var key=new TextBox{Text=_serverSettings.AccessKey,PasswordChar='●'};panel.Children.Add(Label("ZUGRIFFSSCHLÜSSEL"));panel.Children.Add(key);
        var keyActions=Row();keyActions.Children.Add(Button("Anzeigen / Verbergen",()=>{key.PasswordChar=key.PasswordChar=='\0'?'●':'\0';return Task.CompletedTask;}));
        keyActions.Children.Add(Button("Kopieren",async ()=>{if(Clipboard!=null)await Clipboard.SetTextAsync(key.Text??"");}));
        keyActions.Children.Add(Button("Neuer Schlüssel",()=>{key.Text=new ServerSettings().AccessKey;return Task.CompletedTask;}));panel.Children.Add(keyActions);
        var defaultDjFolder=new TextBox{Text=_serverSettings.DefaultDjFolder,PlaceholderText="Standard-Musikordner für DJ-Radio"};panel.Children.Add(Label("DJ-RADIO · STANDARD-MUSIKORDNER"));panel.Children.Add(defaultDjFolder);
        panel.Children.Add(new TextBlock{Text="Ohne ausdrücklich gewählte Quelle nutzt die DJ-Automatik diesen indexierten Ordner und bevorzugt bisher ungehörte Titel. Gewählte Ordner und Playlisten bleiben erhalten.",TextWrapping=TextWrapping.Wrap});
        var ffmpeg=new TextBox{Text=_serverSettings.FfmpegPath};panel.Children.Add(Label("FFMPEG MIT LIBMP3LAME (PFAD ODER FFMPEG)"));panel.Children.Add(ffmpeg);
        var cache=new NumericUpDown{Minimum=64,Maximum=65536,Value=_serverSettings.CacheMegabytes};panel.Children.Add(Label("STREAMING-CACHE IN MB · 96 / 160 / 256 / 320 KBIT/S"));panel.Children.Add(cache);
        var pfx=new TextBox{Text=_serverSettings.CertificatePath,PlaceholderText="Optional: vollständiger Pfad zur PFX-Datei"};panel.Children.Add(pfx);
        var password=new TextBox{PasswordChar='●',Text=_serverSettings.CertificatePassword,PlaceholderText="PFX-Passwort (nur diese Sitzung; alternativ CRATEBASE_TLS_PASSWORD)"};panel.Children.Add(password);
        panel.Children.Add(new TextBlock{Text="LAN ohne Zertifikat ist unverschlüsselt: nur im eigenen Netz verwenden. Portfreigabe für unterwegs ausschließlich vor HTTPS. Cache liegt unter Cratebase, Originale bleiben unverändert.",TextWrapping=TextWrapping.Wrap,Foreground=Brushes.Orange,FontSize=12});
        var linkDownloads=new CheckBox{Content="Link-Downloads für berechtigte Hörraum-Einladungen erlauben",IsChecked=_serverSettings.AllowListeningDownloads};panel.Children.Add(linkDownloads);var downloadFolder=new TextBox{Text=_serverSettings.ListeningDownloadFolder,PlaceholderText="Ordner für Cratebase Downloads"};panel.Children.Add(downloadFolder);
        var hostPlayback=new CheckBox{Content="Hörraum-Wiedergabe über diesen Desktop-PC erlauben",IsChecked=_serverSettings.AllowHostRoomPlayback};panel.Children.Add(hostPlayback);
        var web=new CheckBox{Content="Weboberfläche für Collab & gemeinsames Hören aktivieren",IsChecked=_serverSettings.WebEnabled};panel.Children.Add(web);
        var allowWebHttp=new CheckBox{Content="Webzugriff ohne HTTPS erlauben (unverschlüsselt)",IsChecked=_serverSettings.WebAllowHttp};panel.Children.Add(allowWebHttp);
        var publicUrl=new TextBox{Text=_serverSettings.WebPublicAddress,PlaceholderText="https://deine-dyndns-domain:8443"};panel.Children.Add(Label("ÖFFENTLICHE WEBADRESSE · PORT FREI WÄHLBAR"));panel.Children.Add(publicUrl);
        var proxy=new CheckBox{Content="HTTPS endet an einem Reverse Proxy auf diesem PC (nur Loopback vertrauen)",IsChecked=_serverSettings.WebBehindLocalHttpsProxy};panel.Children.Add(proxy);
        panel.Children.Add(new TextBlock{Text="Web-Gäste melden sich mit einer Collab-Einladung an, nicht mit dem Android-Hauptschlüssel. DynDNS und Portweiterleitung müssen auf diesen Server bzw. den HTTPS-Proxy zeigen. WebUI läuft unter /web/. Ohne eigenes Zertifikat: lokaler HTTPS-Reverse-Proxy; dann Server auf localhost lassen. HTTP funktioniert nur mit der ausdrücklichen Option oben; dabei sind Einladungen, Sitzungen und Musik unverschlüsselt.",TextWrapping=TextWrapping.Wrap});
        panel.Children.Add(Button("Webadresse kopieren",async()=>{var link=LibraryServer.WebInvitationLink(publicUrl.Text??"","validation",allowWebHttp.IsChecked==true);if(Clipboard!=null)await Clipboard.SetTextAsync(link.Split('#')[0]);}));
        var buttons=Row();
        buttons.Children.Add(Button("Speichern & starten",async ()=>
        {
            try
            {
                await _server.StopAsync();
                var next=new ServerSettings{DefaultDjFolder=defaultDjFolder.Text?.Trim()??"",AllowListeningDownloads=linkDownloads.IsChecked==true,ListeningDownloadFolder=downloadFolder.Text??"",AllowHostRoomPlayback=hostPlayback.IsChecked==true,Enabled=auto.IsChecked==true,AllowLan=lan.IsChecked==true,Port=(int)(port.Value??5874),AccessKey=key.Text??"",FfmpegPath=ffmpeg.Text??"ffmpeg",CacheMegabytes=(int)(cache.Value??2048),CertificatePath=pfx.Text??"",CertificatePassword=password.Text??"",WebEnabled=web.IsChecked==true,WebAllowHttp=allowWebHttp.IsChecked==true,WebPublicAddress=publicUrl.Text?.Trim()??"",WebBehindLocalHttpsProxy=proxy.IsChecked==true};
                await _server.StartAsync(next);_serverStartupError=null;_serverSettings=next;await _state.WriteAsync("mobile-server-v1",JsonSerializer.Serialize(next));status.Text=_server.Address;
            }
            catch(Exception ex){status.Text="Start fehlgeschlagen: "+ex.Message;}
        }));
        buttons.Children.Add(Button("Server deaktivieren",async ()=>{await _server.StopAsync();_serverSettings.Enabled=false;auto.IsChecked=false;await _state.WriteAsync("mobile-server-v1",JsonSerializer.Serialize(_serverSettings));status.Text="Ausgeschaltet";}));
        buttons.Children.Add(Button("Schließen",()=>{dialog.Close();return Task.CompletedTask;}));panel.Children.Add(buttons);
        dialog.Content=new ScrollViewer{Content=panel};await dialog.ShowDialog(this);
    }
}
