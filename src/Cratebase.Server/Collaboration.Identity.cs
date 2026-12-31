namespace Cratebase.Server;
public sealed partial class Collaboration
{
    public string ParticipantName {get;private set;}=Environment.UserName;
    internal Action<CollabState>? ReverseRegistryChanged;
    public async Task InitializeIdentityAsync(CancellationToken ct=default){var current=await ReadAsync(ct);LoadTransferLimits(current);ParticipantName=string.IsNullOrWhiteSpace(current.DisplayName)?Environment.UserName:current.DisplayName;}
    public async Task SetParticipantNameAsync(string name,CancellationToken ct=default)
    {
        name=name.Trim();if(name.Length is <1 or >64||name.Any(char.IsControl))throw new ArgumentException("Anzeigename muss 1–64 Zeichen enthalten.");
        await ChangeAsync(s=>s.DisplayName=name,ct);ParticipantName=name;
    }
    private string RoomActor(CollabGrant grant,CollabRoomCommand command)
    {
        if(command.ActorName=="Privater Hörer")return "Privater Hörer";
        if(nativeRoomGrants.Values.Any(g=>g.Id==grant.Id))return HostPublicPresence?ParticipantName:"Privater Hörer";
        if(command.ClientId is {} client&&listeners.TryGetValue((grant.RootId,grant.Id,client),out var person))return person.Public?person.Name:"Privater Hörer";
        if(command.ActorName is {} name){name=name.Trim();if(name.Length is <1 or >64||name.Any(char.IsControl))throw new ArgumentException("Ungültiger Anzeigename.");return name;}
        return "Einladung · "+grant.Label;
    }
}
