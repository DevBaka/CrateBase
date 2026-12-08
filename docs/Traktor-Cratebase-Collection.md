# Cratebase-Markierungen in Traktor

Unter Playlists erscheint ein verwalteter Ordner **Cratebase Collection**:

- Persönliche Collection: selbst gesetzte Tags, mit den persönlichen Tag-Werten.
- Club Collection: ausschließlich Club-markierte Tracks.
- Shared Collection: lokal verfügbare Tracks gemeinsamer Collections sowie bereits markierte Bibliothekstracks, deren gemeinsame Kopie noch nicht vorbereitet wurde.

Jeder Bereich enthält **Alle Tracks**, **Nach Tags** und **Nach Genre**.
Genre-Aliase folgen derselben Sortierung wie der Club-Export, etwa
Techno / Hard Techno, House / Tech House oder Hardstyle / Allgemein.
Genre und Subgenre sind jeweils Ordner. In jedem dieser Ordner liegen
**Alle Tracks** sowie Playlisten für die dort belegten Tags, zum Beispiel
**House → Deep House → Chill** oder **Techno → Hard Techno → Dark**.
Die Tag-Playlisten direkt im Genre-Ordner umfassen dessen sämtliche Subgenres;
die Playlisten im Subgenre enthalten nur dessen passende Tracks. Leere
Tag-Playlisten werden dort nicht erzeugt. Der zusätzliche Bereich **Nach Tags**
bleibt als genreübergreifende Ansicht erhalten.
Tracks können in mehreren Tag-Playlisten stehen. Gleiche bekannte Datei-Hashes
werden innerhalb eines Bereichs zusammengefasst. Noch nicht heruntergeladene
Remote-Tracks und nicht erreichbare Dateien erhalten keinen unspielbaren Verweis.

Cratebase aktualisiert die eingerichtete Traktor-Quelle und das konfigurierte
Cratebase-Edition-Profil im Hintergrund ungefähr einmal pro Minute. Solange
Traktor läuft, werden dessen NML-Dateien nicht überschrieben; die Aktualisierung
erfolgt nach dem Schließen. Bereits geöffnetes Traktor muss die Collection beim
nächsten Start neu einlesen. Der Live-Stems-Launcher aktualisiert die Playlisten
auch unmittelbar vor dem Traktor-Start, wenn die Desktop-App installiert ist.

Es wird nur der verwaltete Playlist-Ordner ersetzt. Andere Playlisten bleiben
erhalten. Bereits vorhandene Collection-ENTRYs einschließlich Cues und Beatgrids
werden unverändert übernommen; neue erreichbare Tracks werden ergänzt. Es werden
keine Audiodateien oder Datei-Tags verändert. Vor jeder NML-Änderung wird die
vorherige Datei vollständig gesichert. Bei zwischenzeitlicher Dateiänderung oder
einem inzwischen gestarteten Traktor wird das Ersetzen ausgelassen.

Zusätzlich liegt eine separat importierbare Datei unter
`%LOCALAPPDATA%\Cratebase\traktor-export\Cratebase-Collection.nml`.
Sicherungen liegen darunter im Ordner `backups`, der letzte Abgleichstatus in
`status.json`. Auch **NML exportieren** im aktuellen Workspace enthält den
verwalteten Bereich. Das ist eine Playlist-Projektion; sie ersetzt keinen
allgemeinen Konfliktabgleich unabhängig geänderter Traktor-Collections.
