# DJ-Software einrichten

Oben in Cratebase zeigt ein dauerhafter Hinweis die Einrichtung und den Library-Status. **DJ-Software einrichten** öffnet die Konfiguration; noch nicht eingerichtete Installationen werden im Hinweis ausdrücklich zur Wahl der Hauptsoftware aufgefordert. Es erscheint kein blockierender Assistent bei jedem Start.

1. **Traktor** oder **VirtualDJ** als Hauptsoftware wählen. Die zuletzt geänderte erkannte Library ist die anfängliche Empfehlung, keine verbindliche automatische Umstellung.
2. Quellen prüfen: Traktor-`collection.nml` aus den gefundenen `Dokumente/Native Instruments/Traktor*`-Ordnern sowie VirtualDJ-`database.xml` aus Dokumente/LocalAppData/AppData. Die Auswahl zeigt Pfad, Dateigröße und Änderungszeit, damit etwa Laborkopien oder alte Versionen unterscheidbar bleiben. Benutzerdefinierte Pfade lassen sich auswählen; die jeweils andere Software kann unverbunden bleiben.
3. Optional Änderungsüberwachung einschalten. Speichern merkt sich Hauptsoftware und Quellen; es importiert noch nichts.
4. **Library-Stände übernehmen** liest die verbundenen Quellen in Cratebase ein, zuerst die Hauptsoftware. Bei Traktor werden Konflikte wie bisher vorgelegt; VirtualDJ schützt lokal bearbeitete Felder und Playlisten und meldet sie. Anschließend stehen die importierten Quellen im Browser zur Verfügung.

Die App prüft bei aktivierter Überwachung alle 30 Sekunden Datenbank-/NML-Änderungen. Bei VirtualDJ zählen auch Änderungen/Entfernungen in den Listen-, Ordner- und History-Verzeichnissen. Erreichbarkeit und übernommener Stand werden pro Software angezeigt. Ändert sich eine Quelle während des Imports, wird sie nicht fälschlich als aktuell quittiert. Die Überwachung startet keine dauernden Importdialoge und überschreibt keine Originaldatenbanken.

Geöffnete Prozesse werden als **Geöffnet** angezeigt. **Zuletzt geänderte Library** ist eine Heuristik für die zuletzt benutzte Software: Kopien, Backups oder Syncthing können die Änderungszeit ebenfalls beeinflussen. Noch nicht gespeicherte Änderungen einer laufenden DJ-Software können nicht aus deren Library-Datei gelesen werden. Die gespeicherte Hauptsoftware ändert sich deshalb nicht automatisch.

## Abgleichrichtungen

- **Traktor → Cratebase:** NML mit Abgleich-/Konfliktvorschau. **Cratebase → Traktor:** separate NML exportieren, in Traktor übernehmen, anschließend in Cratebase bestätigen. Nicht automatisch gegen die laufende Traktor-Datenbank schreiben.
- **VirtualDJ → Cratebase:** wiederholbarer Import. Bereits importierte Felder werden gegen den letzten VirtualDJ-Stand verglichen; externe Änderungen werden übernommen, wenn der lokale Wert unverändert ist. Lokal abweichende Tags bleiben erhalten; gleichzeitige externe Änderungen werden gemeldet. Listen haben eine entsprechende Prüfung ihrer Reihenfolge/Mitgliedschaft.
- **Cratebase → VirtualDJ:** geordnete `.vdjfolder`-Listen exportieren. Ein vollständiger bidirektionaler Metadaten-/Cue-/Löschabgleich ist noch nicht vorhanden. Die Statusanzeige „importierter Stand aktuell“ bedeutet, dass die beobachteten Quelldateien seit der Übernahme unverändert sind, nicht dass beide Programme identische Libraries besitzen.

Die Ersteinrichtung ersetzt keine manuelle Aufnahme-/Rechte-/Ordnerprüfung. Sie verbindet vorhandene Libraries und lässt sich jederzeit erneut öffnen. Source-Dateien und Musik werden durch die Einrichtung nicht verändert.

Prüfung: `--dj-setup-checks`, `--virtualdj-checks`, `--recorder-checks` (enthält Dialog-, Persistenz- und Statusanzeigetests).
