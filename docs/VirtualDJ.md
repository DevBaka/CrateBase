# VirtualDJ-Anbindung

In der Desktop-Library **VirtualDJ** öffnen. **Gespeicherte Library importieren** verwendet die zuletzt gewählte `database.xml`; beim ersten Mal werden die üblichen VirtualDJ-Ordner unter Dokumente, LocalAppData und AppData geprüft. Alternativ die Datei einmal wählen. **Andere database.xml wählen** ermöglicht weitere Laufwerksdatenbanken, z. B. `M:\VirtualDJ\database.xml`.

Importiert werden lokale Dateiverweise, Titel/Artist/Album/Genre/Kommentar, BPM, Key, Dauer, Format, Bitrate und bei neuen Tracks Bewertungen/Playcount. Die Scan-BPM stehen als Sekunden pro Beat in VirtualDJ und werden in BPM umgerechnet. Fehlende Dateien bleiben sichtbar; ein vorheriger Musikscan ist nicht nötig. Bereits bekannte Tracks werden anhand des absoluten Dateipfads zugeordnet. Eigene Tags, Bewertungen und Club/Extended/Intro/Trash/Banger-Markierungen bleiben bei vorhandenen Tracks erhalten; Metadatenlücken werden ergänzt. Nach dem ersten Import folgen unveränderte importierte Felder späteren VirtualDJ-Änderungen; lokal bearbeitete Felder werden geschützt und gleichzeitige Änderungen gemeldet.

Cues und Grid-Marker liegen getrennt von Traktor-Cues unter einer VirtualDJ-Quelle. Sie werden im Set-Planer angezeigt und Grid-Marker können dessen Analyse unterstützen. Andere POI-Typen werden als sonstige Marker übernommen. Variable Beatgrids, Loop-Längen, CustomMix-/Action-Daten und sämtliche herstellerspezifischen Sonderfelder werden noch nicht vollständig übersetzt.

Listen aus `MyLists`, `My Lists`, `Folders`, `Playlists` und `History` neben der Datenbank erscheinen einschließlich Unterordnern unter der importierten VirtualDJ-Gruppe. Unterstützt sind `VirtualFolder`-XML (`.xml`/`.vdjfolder`) sowie `.m3u`/`.m3u8`. Geordnete XML-Listen beachten `idx`. URLs und virtuelle Streaming-Dateien werden nicht als lokale Dateien importiert. Dynamische Filterregeln werden nicht nachgebaut; nicht unterstützte XML-Listen werden gemeldet.

Wiederholter Import verwendet gespeicherte Knoten-IDs. Unveränderte importierte Listen erhalten die aktuelle VirtualDJ-Reihenfolge/Mitgliedschaft. Hat man die Liste in Cratebase bearbeitet, wird ihr Inhalt beibehalten und ein Hinweis angezeigt. In VirtualDJ entfernte komplette Listen werden nicht automatisch in Cratebase gelöscht. Bei Abbruch bleiben bereits importierte Daten erhalten; erneut importieren ist möglich. Das ist ein wiederholbarer Import mit Schutz lokaler Änderungen, kein vollständiger bidirektionaler Konfliktabgleich.

**Aktuelle Ansicht exportieren** exportiert die gesamte aktuell gefilterte/sortierte Ansicht, nicht nur die geladene Tabellen-Seite. **Club Collection exportieren** exportiert alle Club-markierten Tracks. Beide erzeugen eine separate geordnete `.vdjfolder`-Liste mit absoluten Dateiverweisen. In VirtualDJs Listenordner übernehmen und dort öffnen; beim Umzug auf einen anderen PC müssen die Musikpfade erreichbar sein. Die Funktion kopiert keine Audiodateien und exportiert weder Cue-Daten noch eine komplette Datenbank. Für eine Hierarchie jede gewünschte Playlist separat exportieren.

Die Quelldatenbank wird ausschließlich gelesen. Auch beim Listenexport wird `database.xml` nicht überschrieben. VirtualDJ sollte vor einem Import seinen aktuellen Stand gespeichert haben; Änderungen werden mit einem weiteren Import eingelesen. Ein echter Import-/Öffnungstest in VirtualDJ steht noch aus; automatisiert geprüft sind native Formatfixtures, Datenbank-/Cue-Zuordnung, Reihenfolge, Wiederholbarkeit, lokale Konflikte und abgebrochene Exporte.

Formatgrundlagen: [VirtualDJ-Datenbank](https://virtualdj.com/wiki/VDJ_database.html), [VirtualDJ-Listenformat seit 2024](https://virtualdj.com/wiki/lists.html).

Regression: `dotnet run --project tests/Cratebase.IntegrationTests -c Release -- --virtualdj-checks`.

Die gemeinsame Quellenwahl und Änderungsanzeige beschreibt [DJ-Ersteinrichtung](DJ-Ersteinrichtung.md).
