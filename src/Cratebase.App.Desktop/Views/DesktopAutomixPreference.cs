using System.Text.Json;
using Cratebase.Core.Abstractions;

namespace Cratebase.App.Desktop.Views;

public sealed record DesktopAutomixPreference(bool Enabled=false,long? Root=null,string Style="genre",string Mode="dj")
{
    public static string NextMode(string mode)=>mode switch{"order"=>"shuffle","shuffle"=>"dj",_=>"order"};
    public static string Label(string mode)=>mode switch{"shuffle"=>"⤨ Zufällig","dj"=>"DJ-Automatik ↔",_=>"↔ Der Reihe nach"};
    private const string Key="desktop-automix-preference-v1";
    public static async Task<DesktopAutomixPreference> ReadAsync(IWorkspaceStateStore state)
        => JsonSerializer.Deserialize<DesktopAutomixPreference>(await state.ReadAsync(Key)??"{}")??new();
    public Task SaveAsync(IWorkspaceStateStore state)=>state.WriteAsync(Key,JsonSerializer.Serialize(this));
}
