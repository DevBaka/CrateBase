using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Cratebase.Core.Models;
using Cratebase.Server;
namespace Cratebase.App.Desktop.Views;

public sealed partial class CollaborationWindow
{
    private sealed record TagChoice(string Name,string Kind,Guid? Author=null){public override string ToString()=>Name;}
    private readonly ComboBox tagView=new(){Name="CollabTagView",MinWidth=260};
    private readonly ComboBox personalListFilter=new(){MinWidth=180,PlaceholderText="Persönliche Merkliste"};
    private readonly WrapPanel peerSharedTargets=new();
    private readonly WrapPanel roomSharedTargets=new();
    private Dictionary<long,CollabTrack> rawRows=[];
    private CollabTrack? reviewSource;
    private readonly TextBlock reviewTitle=new(){Text="Track im Freunde-Browser wählen oder aktuellen Raum-Track übernehmen."};
    private readonly TextBox reviewComparison=new(){IsReadOnly=true,AcceptsReturn=true,MinHeight=120,TextWrapping=Avalonia.Media.TextWrapping.Wrap};
    private readonly TextBox personalReview=new(){Name="CollabPersonalReview",AcceptsReturn=true,MinHeight=100,PlaceholderText="Persönliche Meinung / Review",TextWrapping=Avalonia.Media.TextWrapping.Wrap};
    private readonly TextBox personalComment=new(){PlaceholderText="Eigener Metadaten-Kommentar"};
    private readonly TextBox personalGenre=new(){PlaceholderText="Eigenes Genre",Width=220};
    private readonly TextBox personalSubGenre=new(){PlaceholderText="Eigenes Subgenre",Width=220};
    private readonly TextBox personalLists=new(){PlaceholderText="Persönliche Merklisten (mit ; trennen)"};
    private readonly NumericUpDown personalRating=new(){Name="CollabPersonalRating",Minimum=0,Maximum=5,Value=null,Width=100};
    private readonly CheckBox personalClub=new(){Content="Club",IsThreeState=true},personalExtended=new(){Content="Extended",IsThreeState=true},personalIntro=new(){Content="Intro",IsThreeState=true},personalTrash=new(){Content="Trash",IsThreeState=true};
    private readonly CheckBox personalChill=new(){Content="Chill",IsThreeState=true};
    private readonly CheckBox personalBanger=new(){Content="Banger",IsThreeState=true};
    private readonly CheckBox shareActivities=new(){Content="Meine Collection-Übernahmen im Feed veröffentlichen"};
    private readonly ListBox activityList=new(){MinHeight=150};
    private readonly TextBox downloadFolder=new(){IsReadOnly=true,Width=480,PlaceholderText="Ordner für bewusste Downloads / Exporte"};
    private Control BuildTagSelector()
    {
        tagView.ItemsSource=new TagChoice[]{new("Nur vom Besitzer","owner"),new("Nur eigene Tags","own"),new("Beides · eigene Werte haben Vorrang","both")};tagView.SelectedIndex=0;
        tagView.SelectionChanged+=async(_,_)=>{if(!suppress&&job==null)await Run(async()=>{await Page();status.Text="Angezeigte Tag-Ansicht wird bei Übernahme angewendet. Reviews & Feed zeigt die Werte aller Autoren getrennt.";});};
        personalListFilter.SelectionChanged+=async(_,_)=>{if(!suppress&&job==null)await Run(async()=>{offset=0;await Page();});};
        return Line(new TextBlock{Text="Tags / Übernahme:"},tagView,personalListFilter,Do("Track bewerten / Autoren laden",async()=>{if(table.SelectedItem is CollabTrack track){await SelectReview(track);ShowReviews();}}),Do("Auswahl im Hörraum starten",()=>SendRoomCommand("play",(table.SelectedItem as CollabTrack)?.Id)));
    }
    private Control BuildReviews()
    {
        var panel=Stack();panel.Children.Add(reviewTitle);panel.Children.Add(reviewComparison);
        panel.Children.Add(new TextBlock{Text="Eigene Werte bleiben privat. Unbestimmte Checkbox = kein eigener Wert; 0 Sterne = bewusst unbewertet. In ‚Beides‘ überschreiben ausdrücklich gesetzte eigene Werte die Besitzerwerte. Die Tabelle zeigt genau das Übernahme-Ergebnis.",TextWrapping=Avalonia.Media.TextWrapping.Wrap});
        panel.Children.Add(Line(personalClub,personalExtended,personalIntro,personalBanger,personalChill,personalTrash,new TextBlock{Text="Sterne"},personalRating,personalGenre,personalSubGenre));
        panel.Children.Add(personalComment);panel.Children.Add(personalReview);panel.Children.Add(personalLists);
        panel.Children.Add(Line(Do("Privat speichern",()=>SaveReview(false)),Do("Review & Bewertung veröffentlichen",()=>SaveReview(true)),Do("Autoren aktualisieren",async()=>{if(reviewSource!=null)await SelectReview(reviewSource);})));
        panel.Children.Add(shareActivities);
        panel.Children.Add(Line(Do("Feed aktualisieren",RefreshFeed),Do("Feed-Track ansehen",async()=>
        {
            if(peer==null||activityList.SelectedItem is not CollabActivity activity)return;
            var track=await client.TrackAsync(peer,activity.TrackId,Token);await SelectReview(track);status.Text="Feed-Track geladen. Aktuelle Tag-Ansicht gilt auch für Raum-Track-Übernahmen.";
        })));
        activityList.ItemTemplate=new FuncDataTemplate<CollabActivity>((a,_)=>new TextBlock{Text=a==null?"":$"{a.AtUtc.ToLocalTime():g} · {a.Author} · {(a.Kind=="collection"?"Collection-Übernahme":"Review/Bewertung")} · {a.Artist} – {a.Title} · {a.Rating?.ToString()??"–"}/5\n{a.Text}",TextWrapping=Avalonia.Media.TextWrapping.Wrap});
        panel.Children.Add(activityList);return new ScrollViewer{Content=panel};
    }
    private CollabTrack SelectedTags(CollabTrack source,CollabState state)
    {
        if(catalog==null)return source;var identity=Collaboration.TrackIdentity(catalog.HostId,source.Id);
        state.PersonalTags.TryGetValue(identity,out var own);var choice=tagView.SelectedItem as TagChoice;
        var result=source;
        if(choice?.Kind=="own")result=Collaboration.ApplyTags(source,own,false);
        if(choice?.Kind=="both")result=Collaboration.ApplyTags(source,own,true);
        if(choice?.Kind=="author")
        {
            var review=state.CachedReviews.GetValueOrDefault(identity)?.FirstOrDefault(r=>r.AuthorId==choice.Author);
            result=Collaboration.ApplyTags(source,review?.Tags,false);
        }
        var others=(state.CachedReviews.GetValueOrDefault(identity)??[]).Where(r=>r.AuthorId!=catalog.ViewerId).ToArray();
        var trash=others.Where(r=>r.Tags.Trash==true).Select(r=>r.Author).Concat(source.Trash?new[]{peer?.Name??"Besitzer"}:[]);
        var banger=others.Where(r=>r.Tags.Banger==true).Select(r=>r.Author).Concat(source.Banger?new[]{peer?.Name??"Besitzer"}:[]);
        return result with{PeerTrashNote=string.Join(", ",trash.Distinct()),PeerBangerNote=string.Join(", ",banger.Distinct())};
    }
    private async Task SelectReview(CollabTrack selected)
    {
        if(peer==null||catalog==null)return;
        var currentPeer=peer;var source=rawRows.GetValueOrDefault(selected.Id)??selected;reviewSource=source;
        if(!offline)
        {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(Token);timeout.CancelAfter(TimeSpan.FromSeconds(8));
            try{await client.ReviewsAsync(currentPeer,catalog.HostId,source.Id,timeout.Token);}catch(Exception ex) when(ex is HttpRequestException or IOException or OperationCanceledException){if(Token.IsCancellationRequested)throw;status.Text="Reviews offline: "+ex.Message;}
        }
        var state=await store.ReadAsync(Token);await client.RefreshLocalTagsAsync(state,catalog.HostId,[source.Id],Token);var identity=Collaboration.TrackIdentity(catalog.HostId,source.Id);var own=state.PersonalTags.GetValueOrDefault(identity)??new();
        var reviews=state.CachedReviews.GetValueOrDefault(identity)??[];
        var choice=tagView.SelectedItem as TagChoice;
        var authors=state.CachedReviews.Where(p=>p.Key.StartsWith(catalog.HostId.ToString("N")+":",StringComparison.Ordinal)).SelectMany(p=>p.Value).DistinctBy(r=>r.AuthorId).Select(r=>new TagChoice(r.Author,"author",r.AuthorId));
        suppress=true;try{tagView.ItemsSource=new TagChoice[]{new("Nur vom Besitzer","owner"),new("Nur eigene Tags","own"),new("Beides · eigene Werte haben Vorrang","both")}.Concat(authors).ToArray();tagView.SelectedItem=tagView.ItemsSource!.Cast<TagChoice>().FirstOrDefault(c=>c.Kind==choice?.Kind&&c.Author==choice?.Author)??tagView.ItemsSource.Cast<TagChoice>().First();}finally{suppress=false;}
        reviewTitle.Text=source.Artist+" – "+source.Title;
        static string Flag(bool? value)=>value switch{true=>"ja",false=>"nein",null=>"–"};
        static string Describe(CollabPersonalTags t)=>$"{t.Rating?.ToString()??"–"}/5 · Club {Flag(t.Club)} / Extended {Flag(t.Extended)} / Intro {Flag(t.Intro)} / Banger {Flag(t.Banger)} / Trash {Flag(t.Trash)} · {t.Genre} / {t.SubGenre}\nKommentar: {t.Comment}\nReview: {t.Review}";
        reviewComparison.Text=$"Besitzer: {source.Rating}/5 · Club {Flag(source.Club)} / Extended {Flag(source.Extended)} / Intro {Flag(source.Intro)} / Banger {Flag(source.Banger)} / Trash {Flag(source.Trash)} · {source.Genre} / {source.SubGenre}\nKommentar: {source.Comment}\n\nEigene: {Describe(own)}\n\n"+string.Join("\n\n",reviews.Select(r=>$"{r.Author}: {Describe(r.Tags)}"));
        personalClub.IsChecked=own.Club;personalExtended.IsChecked=own.Extended;personalIntro.IsChecked=own.Intro;personalTrash.IsChecked=own.Trash;personalBanger.IsChecked=own.Banger;personalChill.IsChecked=own.Chill;personalRating.Value=own.Rating;
        personalGenre.Text=own.Genre;personalSubGenre.Text=own.SubGenre;personalComment.Text=own.Comment;personalReview.Text=own.Review;personalLists.Text=string.Join("; ",own.Lists??[]);
        await Page();
    }
    private CollabPersonalTags EditorTags()=>new(personalClub.IsChecked,personalExtended.IsChecked,personalIntro.IsChecked,personalTrash.IsChecked,personalGenre.Text,personalSubGenre.Text,personalComment.Text,personalRating.Value is {} rating?(int)rating:null,personalLists.Text?.Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries),personalReview.Text,personalBanger.IsChecked,Chill:personalChill.IsChecked);
    private void FillSharedTargets(CollabState state)
    {
        foreach(var (panel,room) in new[]{(peerSharedTargets,false),(roomSharedTargets,true)})
        {
            panel.Children.Clear();foreach(var collection in state.Collections)
            {
                var captured=collection;panel.Children.Add(Do(collection.Name,async()=>
                {
                    if(peer==null||catalog==null)throw new ArgumentException("Zuerst Freigabe auswählen.");
                    var selected=room?roomState?.Track is {} current?new[]{current}:[]:table.SelectedItems.OfType<CollabTrack>().ToArray();
                    if(selected.Length==0)throw new ArgumentException("Track auswählen.");
                    var shared=await store.EnableSharedAsync(captured.RootId,ct:Token);
                    foreach(var source in selected)
                    {
                        var chosen=await SelectImportTags(rawRows.GetValueOrDefault(source.Id)??source);
                        var local=await client.ImportTrackAsync(peer,catalog,chosen,shared.Directory!,Token,true,shared);
                        await playlists.AddTracksAsync(await store.SharedInboxAsync(shared.RootId,Token),[local.Id],Token);await ShareCollectionActivity(source,shared.Name);
                    }
                    await changed();status.Text="In „"+shared.Name+"“ kopiert. Gekoppelte PCs übernehmen die gemeinsame Auswahl automatisch.";
                }));
            }
        }
    }
    private async Task SaveReview(bool publish)
    {
        if(peer==null||catalog==null||reviewSource==null)throw new ArgumentException("Zuerst Track auswählen.");var source=reviewSource;var tags=EditorTags();
        await client.SavePersonalAsync(catalog.HostId,source,tags,Token);await changed();
        if(publish)await client.PublishReviewAsync(peer,source.Id,tags,Token);
        await SelectReview(source);status.Text=publish?"Review und gewählte Tags veröffentlicht.":"Persönliche Bewertung lokal gespeichert; nicht veröffentlicht.";
    }
    private async Task RefreshFeed(){if(peer==null)return;activityList.ItemsSource=await client.FeedAsync(peer,Token);}
    private void ShowReviews()
    {
        if(communityWindow==null){communityWindow=new Window{Title="Cratebase · Community · Reviews & Feed",Width=960,Height=760,MinWidth=650,MinHeight=500,WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=BuildReviews()};
            // Keep the existing review controls and drafts when closing/reopening this workspace.
            communityWindow.Closing+=(_,e)=>{if(!lifetime.IsCancellationRequested){e.Cancel=true;communityWindow.Hide();}};
        }
        communityWindow.Show(this);communityWindow.Activate();
    }
    private void ResetPersonalView()
    {suppress=true;try{tagView.SelectedIndex=0;personalListFilter.SelectedItem=null;reviewSource=null;activityList.ItemsSource=null;rawRows.Clear();}finally{suppress=false;}}
    private async Task ChooseDownloadFolder()
    {if(peer==null)throw new ArgumentException("Zuerst Freigabe auswählen.");var directory=await PickDirectory();if(directory==null)return;await store.ChangeAsync(s=>s.DownloadFolders[peer.Id]=directory,Token);downloadFolder.Text=directory;}
    private async Task<string?> DownloadDirectory()
    {
        if(peer==null)return null;var state=await store.ReadAsync(Token);if(state.DownloadFolders.TryGetValue(peer.Id,out var folder)&&Directory.Exists(folder))return folder;
        await ChooseDownloadFolder();return (await store.ReadAsync(Token)).DownloadFolders.GetValueOrDefault(peer.Id);
    }
    private async Task<CollabTrack> SelectImportTags(CollabTrack source)
    {
        if(peer==null||catalog==null)return source;
        if(!offline&&(tagView.SelectedItem as TagChoice)?.Kind=="author")await client.ReviewsAsync(peer,catalog.HostId,source.Id,Token);
        var state=await store.ReadAsync(Token);await client.RefreshLocalTagsAsync(state,catalog.HostId,[source.Id],Token);return SelectedTags(source,state);
    }
    private async Task ShareCollectionActivity(CollabTrack source,string name)
    {
        if(shareActivities.IsChecked!=true||peer==null)return;
        try{await client.PublishCollectionActivityAsync(peer,source.Id,name,Token);}catch(Exception ex) when(ex is HttpRequestException or IOException){status.Text="Übernahme fertig; Feed-Eintrag nicht gesendet: "+ex.Message;}
    }
    private async Task ImportClub()
    {
        if(peer==null||catalog==null)return;var selected=table.SelectedItems.OfType<CollabTrack>().ToArray();
        if(selected.Length==0&&roomState?.Track is {} current)selected=[SelectedTags(current,await store.ReadAsync(Token))];
        if(selected.Length==0)return;var directory=await DownloadDirectory();if(directory==null)return;
        foreach(var remote in selected){var chosen=await SelectImportTags(rawRows.GetValueOrDefault(remote.Id)??remote);var local=await client.ImportTrackAsync(peer,catalog,chosen with{Club=true},directory,Token,true);await store.QueryFlagAsync(local.Id,"club",true,Token);await ShareCollectionActivity(remote,"Club Collection");}
        await changed();status.Text="In Club Collection mit ausgewählten Tags übernommen.";
    }
}

