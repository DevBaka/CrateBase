using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
namespace Cratebase.Server;

public sealed record CollabHostInfo(int Port,string[] Addresses);
public static class CollabPairing
{
    private const string Prefix="cratebase://join/";
    public static string Encode(CollabInvitation invitation)=>Prefix+Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(invitation)).TrimEnd('=').Replace('+','-').Replace('/','_');
    public static CollabInvitation Decode(string text)
    {
        text=text.Trim();if(text.Length is <1 or >32768)throw new ArgumentException("Einladungscode fehlt oder ist zu lang.");
        try
        {
            if(Uri.TryCreate(text,UriKind.Absolute,out var web)&&web.Scheme is "http" or "https")
            {
                var join=web.Fragment.TrimStart('#').Split('&').Select(p=>p.Split('=',2)).FirstOrDefault(p=>p.Length==2&&p[0]=="join");
                if(join==null)throw new FormatException();text=Uri.UnescapeDataString(join[1]);
            }
            if(text.StartsWith(Prefix,StringComparison.OrdinalIgnoreCase))
            {var encoded=text[Prefix.Length..].Replace('-','+').Replace('_','/');text=Encoding.UTF8.GetString(Convert.FromBase64String(encoded.PadRight((encoded.Length+3)/4*4,'=')));}
            var result=JsonSerializer.Deserialize<CollabInvitation>(text)??throw new FormatException();
            if(result.Addresses?.Length>16||result.Name?.Length>200||result.Key==null||result.Key.Length!=64||!result.Key.All(Uri.IsHexDigit))throw new FormatException();
            return result;
        }
        catch(Exception ex) when(ex is JsonException or FormatException){throw new ArgumentException("Ungültiger Einladungscode. Bitte den vollständigen Code vom Freund kopieren.");}
    }
    public static string[] LocalAddresses(int port)
    {
        if(port is <1024 or >65535)throw new ArgumentException("Ungültiger Port.");
        var result=new List<(int Priority,string Url)>();
        foreach(var nic in NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up&&n.NetworkInterfaceType!=NetworkInterfaceType.Loopback))
        {
            var description=(nic.Name+" "+nic.Description).ToLowerInvariant();
            var vpn=new[]{"tailscale","wireguard","zerotier","vpn","tun","tap","netbird","hamachi","radmin"}.Any(description.Contains);
            var virtualAdapter=new[]{"vethernet","docker","virtualbox","vmware","wsl"}.Any(description.Contains);
            foreach(var unicast in nic.GetIPProperties().UnicastAddresses)
            {
                var ip=unicast.Address;if(IPAddress.IsLoopback(ip)||ip.IsIPv6LinkLocal||ip.IsIPv6Multicast||ip.Equals(IPAddress.Any)||ip.Equals(IPAddress.IPv6Any))continue;
                var bytes=ip.GetAddressBytes();if(ip.AddressFamily==AddressFamily.InterNetwork&&bytes[0]==169&&bytes[1]==254)continue;
                if(ip.AddressFamily is not(AddressFamily.InterNetwork or AddressFamily.InterNetworkV6)||ip.AddressFamily==AddressFamily.InterNetworkV6&&ip.ScopeId!=0)continue;
                var address=ip.AddressFamily==AddressFamily.InterNetworkV6?"["+ip+"]":ip.ToString();
                result.Add((vpn?0:virtualAdapter?30:ip.AddressFamily==AddressFamily.InterNetwork?10:20,$"http://{address}:{port}/"));
            }
        }
        return result.OrderBy(p=>p.Priority).Select(p=>p.Url).Distinct().Take(12).ToArray();
    }
}
