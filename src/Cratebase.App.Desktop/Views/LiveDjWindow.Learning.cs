using Avalonia.Controls;
using Avalonia.Layout;
using Cratebase.Analysis;
using Cratebase.App.Desktop.Services;
using Cratebase.Core.Models;
namespace Cratebase.App.Desktop.Views;
public sealed partial class LiveDjWindow
{
    private WindowsMidiInput? learningInput;private DjTelemetryRecorder? learningRecorder;private DjDemonstration? recordedExample;private string? ratedPlanKey;
    private string LearningDirectory=>Path.Combine(Environment.GetEnvironmentVariable("CRATEBASE_DATA_DIR")??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase"),"dj-learning");
    private async Task<Track> LearningTrack(long id){if(library==null)throw new InvalidOperationException("Bibliothek fehlt.");return (await library.QueryAsync(new(new(LibraryTargetKind.Collection,"Collection"),TrackId:id,Limit:1),lifetime.Token)).FirstOrDefault()??throw new InvalidOperationException("Track nicht gefunden.");}
    private Control BuildLearningPanel(){
        var panel=new StackPanel{Spacing=7};var ports=new ComboBox{ItemsSource=WindowsMidiInput.Devices(),MinWidth=260};var info=new TextBlock{TextWrapping=Avalonia.Media.TextWrapping.Wrap,Text="Optional: eigene Übergänge lokal aufzeichnen und bewerten. Der autonome DJ benötigt diese Aufnahme nicht. Traktor-MIDI-Ausgang auf einen eigenen virtuellen Port routen; keine Hardware exklusiv öffnen."};panel.Children.Add(info);
        panel.Children.Add(new TextBlock{TextWrapping=Avalonia.Media.TextWrapping.Wrap,Text="Mapping: Deck A/B = Kanal 1/2; CC20 Fader, CC21 Bass, CC22 Tempo ±8%, CC23 Play, CC30/62 Position als 14-Bit-Wert. Beide Tracks aus der Library zuordnen. Ohne vollständige Telemetrie wird kein Trainingsbeispiel erzeugt."});
        panel.Children.Add(Row(ports,Button("Ports aktualisieren",()=>{ports.ItemsSource=WindowsMidiInput.Devices();return Task.CompletedTask;}),Button("Traktor-Aufnahme starten",async()=>{if(ports.SelectedIndex<0)throw new InvalidOperationException("Virtuellen Traktor-Ausgang wählen.");await StopLearning();var recorder=new DjTelemetryRecorder(LearningDirectory,ports.SelectedItem?.ToString()??"MIDI");var input=new WindowsMidiInput();input.Received+=recorder.Receive;try{input.Open(ports.SelectedIndex);learningRecorder=recorder;learningInput=input;info.Text="Aufnahme läuft lokal: "+recorder.FilePath;}catch{input.Dispose();await recorder.DisposeAsync();throw;}}),Button("Aufnahme stoppen",async()=>{await StopLearning();info.Text=recordedExample==null?"MIDI-Aufzeichnung gespeichert. Noch kein vollständiger Übergang erkannt; Trackzuordnung/Mapping prüfen.":"Übergang erkannt. Mit Gut/Schlecht ausdrücklich für das Lernen bewerten.";})));
        async Task Bind(int deck){if(learningRecorder==null)throw new InvalidOperationException("Aufnahme zuerst starten.");var selected=selection();if(selected.Track is not {} id)throw new InvalidOperationException("Track in der Library auswählen.");var track=await LearningTrack(id);learningRecorder.Bind(deck,track);info.Text=$"Deck {(deck==0?"A":"B")}: {track.DisplayTitle}";}
        panel.Children.Add(Row(Button("Library-Auswahl → Deck A",()=>Bind(0)),Button("Library-Auswahl → Deck B",()=>Bind(1))));
        async Task Rate(bool good){if(learningRecorder?.Dropped>0)throw new InvalidOperationException("MIDI-Aufnahme unvollständig; dieses Beispiel wird nicht gelernt.");if(recordedExample?.Source=="cratebase-reviewed"&&ratedPlanKey!=data?.Plan?.Key)recordedExample=null;var example=learningRecorder?.LastDemonstration??recordedExample;if(example==null){var plan=data?.Plan??throw new InvalidOperationException("Kein demonstrierter oder geplanter Übergang vorhanden.");if(plan.ContinuityFallback)throw new InvalidOperationException("Ausweich-Fades dienen nicht als DJ-Lernbeispiel.");var a=await LearningTrack(plan.TrackId);var b=await LearningTrack(plan.NextTrackId);example=new(Guid.NewGuid(),DateTime.UtcNow,"cratebase-reviewed",a.GenreRaw??"",b.GenreRaw??"",plan.BpmA,plan.BpmB,plan.Markers.StartMs,plan.Markers.IncomingMs,plan.Markers.TradeMs,plan.Markers.EndMs);}
            ratedPlanKey=data?.Plan?.Key;recordedExample=example with{Good=good};await new DjLearningStore(LearningDirectory).SaveAsync(recordedExample,lifetime.Token);info.Text=good?"Guter Übergang gespeichert. Ab drei passenden Bewertungen beeinflusst er die weiche Stilpräferenz; Audio-/Vocal-Prüfungen bleiben wirksam.":"Als ungeeignet gespeichert; wird nicht als positive Stilvorlage verwendet.";
        }
        panel.Children.Add(Row(Button("Diesen Übergang: Gut",()=>Rate(true)),Button("Diesen Übergang: Schlecht",()=>Rate(false))));
        return new Expander{Header="Von meinen Übergängen lernen · Traktor & Bewertungen",Content=panel,IsExpanded=false};
    }
    private async Task StopLearning(){learningInput?.Dispose();learningInput=null;var recorder=learningRecorder;learningRecorder=null;if(recorder!=null){await recorder.DisposeAsync();recordedExample=recorder.Dropped==0?recorder.LastDemonstration:null;}}
}
