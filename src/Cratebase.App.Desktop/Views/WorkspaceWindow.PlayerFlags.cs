using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Cratebase.Core.Models;
using Track=Cratebase.Core.Models.Track;

namespace Cratebase.App.Desktop.Views;

public sealed partial class WorkspaceWindow
{
    private readonly List<KeyValuePair<string,ToggleButton>> _playerFlags=new();
    private Track? _observedPlayerTrack;
    private readonly SemaphoreSlim _playerFlagGate=new(1,1);
    private List<KeyValuePair<string,ToggleButton>> AddPlayerFlags(Panel transport,bool includeCommunity=true,bool inlineCustom=false)
    {
        var created=new List<KeyValuePair<string,ToggleButton>>();
        var remoteLabel=new TextBlock{IsVisible=false,TextWrapping=TextWrapping.Wrap,FontSize=11,Foreground=Brush.Parse("#3597EB")};remoteTagLabels.Add(remoteLabel);transport.Children.Add(remoteLabel);
        var grid=new Grid{ColumnDefinitions=new("*,*,*"),RowDefinitions=new("Auto,Auto,Auto,Auto,Auto,Auto,Auto,Auto,Auto"),RowSpacing=3,ColumnSpacing=4};transport.Children.Add(grid);
        var customGrid=new Grid{ColumnDefinitions=new("*,*,*"),RowDefinitions=new("Auto,Auto"),RowSpacing=3,ColumnSpacing=4};
        Control customHost=inlineCustom?customGrid:new Expander{Header="Eigene Tags · Rechtsklick zum Umbenennen",Content=customGrid,FontSize=10};Grid.SetRow(customHost,7);Grid.SetColumnSpan(customHost,3);grid.Children.Add(customHost);
        foreach(var flag in new[]{("club","Club",0,0),("extended","Extended",0,1),("intro","Intro",0,2),("ok","OK",1,0),("chill","Chill",1,1),("trash","Trash",1,2),("melodic","Melodic",2,0),("abriss","Abriss",2,1),("banger","Banger",2,2),("kinky","Kinky",3,0),("goodvibes","Good Vibes",3,1),("depressed","Depressed",3,2),("remixbootleg","Remixes/Bootleg",4,0),("party","Party",4,1),("classic","Classic",4,2),("dark","Dark",5,0),("uplifting","Uplifting",5,1),("oldschool","Oldschool",5,2),("love","Love",6,0),("funny","Funny",6,1),("custom1","Eigener Tag 1",7,0),("custom2","Eigener Tag 2",7,1),("custom3","Eigener Tag 3",7,2),("custom4","Eigener Tag 4",8,0),("custom5","Eigener Tag 5",8,1),("custom6","Eigener Tag 6",8,2)})
        {
            var button=new ToggleButton {Content=flag.Item2,Padding=new Thickness(5,3),FontSize=11,Height=25,CornerRadius=new CornerRadius(5),HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Stretch,HorizontalContentAlignment=Avalonia.Layout.HorizontalAlignment.Center,IsEnabled=false};
            button.Click+=async (_,_)=>{if(flag.Item1 is "love" or "remixbootleg")ShowPlayerTagMenu(button,flag.Item1);else await Safe(()=>TogglePlayerFlag(flag.Item1));};
            if(flag.Item1.StartsWith("custom",StringComparison.Ordinal)){var rename=new MenuItem{Header="Tag umbenennen …"};rename.Click+=async(_,_)=>await Safe(()=>RenamePlayerCustomTag(flag.Item1));button.ContextMenu=new ContextMenu{ItemsSource=new[]{rename}};}
            ToolTip.SetTip(button,flag.Item2+" für den geladenen Player-Track umschalten");
            var pair=new KeyValuePair<string,ToggleButton>(flag.Item1,button);_playerFlags.Add(pair);created.Add(pair);Grid.SetRow(button,flag.Item3>=7?flag.Item3-7:flag.Item3);Grid.SetColumn(button,flag.Item4);if(flag.Item3>=7)customGrid.Children.Add(button);else grid.Children.Add(button);
        }
        if(!includeCommunity){RefreshPlayerFlags();return created;}
        var targets=new ScrollViewer{Content=_playerCommunityTargets,MaxHeight=48,MaxWidth=310};Grid.SetRow(targets,8);Grid.SetColumnSpan(targets,3);grid.Children.Add(targets);
        _communityTimer.Tick+=(_,_)=>{_communityTimer.Stop();_ =Safe(RefreshCommunityTargetsAsync);};
        _communityPoll.Tick+=(_,_)=>ScheduleCommunityRefresh();_communityPoll.Start();Closed+=(_,_)=>{_communityTimer.Stop();_communityPoll.Stop();};
        _player.PropertyChanged+=(_,e)=>
        {
            if(e.PropertyName!=nameof(_player.CurrentTrack))return;
            if(_observedPlayerTrack!=null)_observedPlayerTrack.PropertyChanged-=PlayerTrackFlagsChanged;
            _observedPlayerTrack=_player.CurrentTrack;
            if(_observedPlayerTrack!=null)_observedPlayerTrack.PropertyChanged+=PlayerTrackFlagsChanged;
            RefreshPlayerFlags();
            _ =Safe(RefreshCommunityTargetsAsync);
        };
        RefreshPlayerFlags();
        return created;
    }
    private void PlayerTrackFlagsChanged(object? sender,System.ComponentModel.PropertyChangedEventArgs e)=>RefreshPlayerFlags();
    private void RefreshPlayerFlags()
    {
        RefreshRemoteTagLabels();
        foreach(var pair in _playerFlags)
        {
            var track=CurrentTaggingTrack;
            var value=track!=null && (pair.Key switch {"club"=>track.ClubReady,"extended"=>track.Extended,"trash"=>track.Trash,"banger"=>track.Banger,"chill"=>track.Chill,"ok"=>track.Ok,"melodic"=>track.Melodic,"abriss"=>track.Abriss,"kinky"=>track.Kinky,"goodvibes"=>track.GoodVibes,"depressed"=>track.Depressed,"remixbootleg"=>track.RemixBootleg,"party"=>track.Party,"classic"=>track.Classic,"dark"=>track.Dark,"uplifting"=>track.Uplifting,"oldschool"=>track.Oldschool,"love"=>track.Love,"sadlove"=>track.Sadlove,"funny"=>track.Funny,"custom1"=>track.Custom1,"custom2"=>track.Custom2,"custom3"=>track.Custom3,"custom4"=>track.Custom4,"custom5"=>track.Custom5,"custom6"=>track.Custom6,"happylove"=>track.Happylove,"remixrap"=>track.Remixrap,"remixmetal"=>track.Remixmetal,"remixpop"=>track.Remixpop,"remixothers"=>track.Remixothers,"remixschlager"=>track.Remixschlager,_=>track.Intro});
            var peer=track?.PeerTagAuthors.GetValueOrDefault(pair.Key);var own=track?.OwnTagFlags.Contains(pair.Key)==true||value&&string.IsNullOrEmpty(peer);
            pair.Value.IsEnabled=track!=null;pair.Value.IsChecked=own;
            pair.Value.Background=own?Accent:!string.IsNullOrEmpty(peer)?Brush.Parse("#3597EB"):Surface;pair.Value.Foreground=own||!string.IsNullOrEmpty(peer)?Brushes.Black:Brushes.White;
            pair.Value.BorderThickness=new Thickness(own&&!string.IsNullOrEmpty(peer)?2:0);pair.Value.BorderBrush=Brush.Parse("#3597EB");
            ToolTip.SetTip(pair.Value,own?"Von dir markiert"+(!string.IsNullOrEmpty(peer)?" · außerdem: "+peer:""):!string.IsNullOrEmpty(peer)?"Markiert von: "+peer+" · klicken, um selbst zu markieren":pair.Key+" für deinen Track umschalten");
        }
    }
    private async Task TogglePlayerFlag(string field,CancellationToken ct=default)
    {
        if(RemoteTagPane is {} remote){await remote.SetRemoteFlagAsync(field,ct:ct);await ReloadBrowsers();await RefreshLists();await RefreshClub();RefreshPlayerFlags();Status("Eigene Kopie gespeichert · Remote-Song getaggt und einsortiert.");return;}
        var loaded=_player.CurrentTrack;
        await _playerFlagGate.WaitAsync(ct);
        try
        {
            if(loaded==null) {Status("Kein Track im Player geladen.");return;}
            var track=await _tracks.GetByIdAsync(loaded.Id);
            if(track==null) {Status("Der geladene Track ist nicht mehr in der Collection.");return;}
            var value=field switch {"club"=>track.ClubReady,"extended"=>track.Extended,"intro"=>track.Intro,"trash"=>track.Trash,"banger"=>track.Banger,"chill"=>track.Chill,"ok"=>track.Ok,"melodic"=>track.Melodic,"abriss"=>track.Abriss,"kinky"=>track.Kinky,"goodvibes"=>track.GoodVibes,"depressed"=>track.Depressed,"remixbootleg"=>track.RemixBootleg,"party"=>track.Party,"classic"=>track.Classic,"dark"=>track.Dark,"uplifting"=>track.Uplifting,"oldschool"=>track.Oldschool,"love"=>track.Love,"sadlove"=>track.Sadlove,"funny"=>track.Funny,"custom1"=>track.Custom1,"custom2"=>track.Custom2,"custom3"=>track.Custom3,"custom4"=>track.Custom4,"custom5"=>track.Custom5,"custom6"=>track.Custom6,"happylove"=>track.Happylove,"remixrap"=>track.Remixrap,"remixmetal"=>track.Remixmetal,"remixpop"=>track.Remixpop,"remixothers"=>track.Remixothers,"remixschlager"=>track.Remixschlager,_=>throw new ArgumentException("Unbekannte Markierung.")};
            var peer=loaded.PeerTagAuthors.ContainsKey(field);var own=loaded.OwnTagFlags.Contains(field)||value&&!peer;
            ct.ThrowIfCancellationRequested();await SetFlag([track.Id],field,!own);
            loaded.OwnTagFlags=(await _query.PersonalFlagsAsync([track.Id])).GetValueOrDefault(track.Id)??new HashSet<string>();
            ScheduleCommunityRefresh();
        }
        finally {RefreshPlayerFlags();_playerFlagGate.Release();}
    }
}
