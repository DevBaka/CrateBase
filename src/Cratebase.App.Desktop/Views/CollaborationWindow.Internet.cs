using Avalonia.Controls;
using Cratebase.Server;
namespace Cratebase.App.Desktop.Views;
public sealed partial class CollaborationWindow
{
    private bool internetLoaded;
    private Action<CollabState>? setInternetValues;
    private Control BuildInternet()
    {
        var panel=Stack();
        var enabled=new CheckBox{Content="Automatisch übers Internet verbinden (öffentliche Vermittlung)",IsChecked=true};
        var relayOnly=new CheckBox{Content="TURN-Relay erzwingen (nur für Diagnose / restriktive Netze)"};
        var turn=new TextBox{PlaceholderText="Optional: turn:anbieter.example:3478"};var user=new TextBox{PlaceholderText="TURN-Benutzername"};var password=new TextBox{PlaceholderText="TURN-Passwort",PasswordChar='●'};var state=new TextBlock{TextWrapping=Avalonia.Media.TextWrapping.Wrap};
        panel.Children.Add(enabled);panel.Children.Add(new TextBlock{Text="Einladungslink erstellen und beim Freund annehmen. PeerJS vermittelt die Verbindung, Google/Cloudflare STUN helfen beim direkten Verbindungsaufbau. Musik und Metadaten bleiben verschlüsselt. Die öffentlichen Dienste sehen Netzwerk-/Verbindungsdaten. Kein VPN und kein eigener VPS für die Direktverbindung nötig.",TextWrapping=Avalonia.Media.TextWrapping.Wrap});
        panel.Children.Add(state);
        var advanced=Stack();advanced.Children.Add(new TextBlock{Text="Falls eine direkte Verbindung an Router/Firewall scheitert: Hier einen gültigen TURN-Zugang eines Anbieters oder einen eigenen eintragen. Öffentliche Signalisierung ist kein garantierter kostenloser Audio-Relay. Zugangsdaten bleiben lokal und stehen nicht im Einladungslink.",TextWrapping=Avalonia.Media.TextWrapping.Wrap});
        foreach(var control in new Control[]{turn,user,password,relayOnly})advanced.Children.Add(control);
        panel.Children.Add(new Expander{Header="Optionaler TURN-Ausweichweg",Content=advanced,IsExpanded=false});
        setInternetValues=s=>{enabled.IsChecked=s.InternetEnabled;relayOnly.IsChecked=s.InternetRelayOnly;var configured=s.IceServers.FirstOrDefault();turn.Text=configured?.Url;user.Text=configured?.Username;password.Text=configured?.Credential;state.Text=store.InternetStatus;};
        panel.Children.Add(Line(Do("Internet-Einstellungen speichern",async()=>
        {
            var url=turn.Text?.Trim();if(!string.IsNullOrEmpty(url)&&!System.Text.RegularExpressions.Regex.IsMatch(url,"^turns?:[a-zA-Z0-9.\\-\\[\\]:]+(?:\\?transport=(udp|tcp))?$"))throw new ArgumentException("TURN-Adresse prüfen, z. B. turn:anbieter.example:3478.");
            if(relayOnly.IsChecked==true&&string.IsNullOrEmpty(url))throw new ArgumentException("Für erzwungenen Relay-Betrieb zuerst TURN-Zugang eintragen.");
            await store.ChangeAsync(s=>{s.InternetEnabled=enabled.IsChecked==true;s.InternetRelayOnly=relayOnly.IsChecked==true;s.IceServers=string.IsNullOrEmpty(url)?[]:[new(url,user.Text,password.Text)];},Token);
            await store.StopInternetAsync();if(enabled.IsChecked==true)await store.GetInternetAsync(Token);state.Text=store.InternetStatus;status.Text="Gespeichert. Bestehende P2P-Verbindungen werden neu aufgebaut.";
        }),Do("Internet-Status prüfen",()=>{state.Text=store.InternetStatus;return Task.CompletedTask;})));
        return panel;
    }
}
