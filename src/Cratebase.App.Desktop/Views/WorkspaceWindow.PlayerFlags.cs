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
    private void AddPlayerFlags(Panel transport)
    {
        var grid=new Grid{ColumnDefinitions=new("*,*,*"),RowDefinitions=new("Auto,Auto,Auto,Auto,Auto,Auto,Auto"),RowSpacing=3,ColumnSpacing=4};transport.Children.Add(grid);
        foreach(var flag in new[]{("club","Club",0,0),("extended","Extended",0,1),("intro","Intro",0,2),("ok","OK",1,0),("chill","Chill",1,1),("trash","Trash",1,2),("melodic","Melodic",2,0),("abriss","Abriss",2,1),("banger","Banger",2,2),("kinky","Kinky",3,0),("goodvibes","Good Vibes",3,1),("depressed","Depressed",3,2),("remixbootleg","Remixes/Bootleg",4,0),("party","Party",4,1),("classic","Classic",4,2),("dark","Dark",5,0),("uplifting","Uplifting",5,1),("oldschool","Oldschool",5,2)})
        {
            var button=new ToggleButton {Content=flag.Item2,Padding=new Thickness(5,3),FontSize=11,Height=25,CornerRadius=new CornerRadius(5),HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Stretch,HorizontalContentAlignment=Avalonia.Layout.HorizontalAlignment.Center,IsEnabled=false};
            button.Click+=async (_,_)=>await Safe(()=>TogglePlayerFlag(flag.Item1));
            ToolTip.SetTip(button,flag.Item2+" für den geladenen Player-Track umschalten");
            _playerFlags.Add(new(flag.Item1,button));Grid.SetRow(button,flag.Item3);Grid.SetColumn(button,flag.Item4);grid.Children.Add(button);
        }
        var targets=new ScrollViewer{Content=_playerCommunityTargets,MaxHeight=48,MaxWidth=310};Grid.SetRow(targets,6);Grid.SetColumnSpan(targets,3);grid.Children.Add(targets);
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
    }
    private void PlayerTrackFlagsChanged(object? sender,System.ComponentModel.PropertyChangedEventArgs e)=>RefreshPlayerFlags();
    private void RefreshPlayerFlags()
    {
        foreach(var pair in _playerFlags)
        {
            var track=_player.CurrentTrack;
            var value=track!=null && (pair.Key switch {"club"=>track.ClubReady,"extended"=>track.Extended,"trash"=>track.Trash,"banger"=>track.Banger,"chill"=>track.Chill,"ok"=>track.Ok,"melodic"=>track.Melodic,"abriss"=>track.Abriss,"kinky"=>track.Kinky,"goodvibes"=>track.GoodVibes,"depressed"=>track.Depressed,"remixbootleg"=>track.RemixBootleg,"party"=>track.Party,"classic"=>track.Classic,"dark"=>track.Dark,"uplifting"=>track.Uplifting,"oldschool"=>track.Oldschool,_=>track.Intro});
            var note=pair.Key=="trash"?track?.PeerTrashNote:pair.Key=="banger"?track?.PeerBangerNote:null;
            pair.Value.IsEnabled=track!=null;pair.Value.IsChecked=value;
            pair.Value.Background=value?Accent:!string.IsNullOrEmpty(note)?Brush.Parse(pair.Key=="trash"?"#642B38":"#635021"):Surface;pair.Value.Foreground=value?Brushes.Black:Brushes.White;
            pair.Value.BorderThickness=new Thickness(string.IsNullOrEmpty(note)?0:2);pair.Value.BorderBrush=Brush.Parse(pair.Key=="trash"?"#EF6470":"#FFCA57");
            ToolTip.SetTip(pair.Value,string.IsNullOrEmpty(note)?pair.Key+" für deinen Track umschalten":note+"\nHäkchen = deine eigene Markierung.");
        }
    }
    private async Task TogglePlayerFlag(string field)
    {
        var loaded=_player.CurrentTrack;
        await _playerFlagGate.WaitAsync();
        try
        {
            if(loaded==null) {Status("Kein Track im Player geladen.");return;}
            var track=await _tracks.GetByIdAsync(loaded.Id);
            if(track==null) {Status("Der geladene Track ist nicht mehr in der Collection.");return;}
            var value=field switch {"club"=>track.ClubReady,"extended"=>track.Extended,"intro"=>track.Intro,"trash"=>track.Trash,"banger"=>track.Banger,"chill"=>track.Chill,"ok"=>track.Ok,"melodic"=>track.Melodic,"abriss"=>track.Abriss,"kinky"=>track.Kinky,"goodvibes"=>track.GoodVibes,"depressed"=>track.Depressed,"remixbootleg"=>track.RemixBootleg,"party"=>track.Party,"classic"=>track.Classic,"dark"=>track.Dark,"uplifting"=>track.Uplifting,"oldschool"=>track.Oldschool,_=>throw new ArgumentException("Unbekannte Markierung.")};
            await SetFlag([track.Id],field,!value);
        }
        finally {RefreshPlayerFlags();_playerFlagGate.Release();}
    }
}
