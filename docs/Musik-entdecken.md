# Musik entdecken / neue Releases

Im Desktop oben im Workspace-Auswahlfeld **Musik entdecken / neue Releases** wählen. Im Web befindet sich **Musik entdecken / neue Releases** über der Library. Die ausgewählte Lobby bestimmt, in welchem Hörraum die Songs landen. Der Besitzer muss Link-Downloads erlauben; eingeladene Nutzer brauchen Streaming, gemeinsames Hören und Link-Rechte.

## Quellen

- **Genre / Künstler:** Song-Suche im öffentlichen YouTube-Music-Katalog. Zum Beispiel `Hard Techno`, `House`, `Hands Up`, `Hardstyle` oder ein Künstlername. Genrebezeichnungen sind Suchbegriffe, keine verifizierte Klassifikation.
- **Neuerscheinungen · Albumjahr:** Album-Suche zum Genre/Künstler und Jahr. Nur Titel aus Alben mit passendem Metadatenjahr werden angeboten. Das ist keine Garantie für das ursprüngliche Erstveröffentlichungsdatum: Reissues sind möglich. Eine leere Ergebnisliste wird nicht mit älteren Songs aufgefüllt.
- **Vorschläge zu einer Playlist:** Öffentlichen YouTube-/YouTube-Music-Playlist-Link einsetzen. YouTube-Music-Radios zu bis zu drei Ausgangssongs liefern Kandidaten. Bereits in der Ausgangsplaylist vorhandene Video-IDs werden ausgeschlossen. Das Radio ist ohne Anmeldung nicht kontopersonalisiert.
- **Songs aus einer Playlist:** Die ersten bis zu 50 Playlist-Einträge werden geprüft und maximal 40 passende Songs angeboten; kein automatischer Komplettdownload.

Standardmäßig werden Katalogsongs bevorzugt und normale Videos ausgeschlossen. Optional können offizielle Musikvideos dazukommen. Reactions, Podcasts, Tutorials, Acapellas, lange DJ-Sets und nicht verfügbare Einträge werden anhand des Typs und der verfügbaren Metadaten aussortiert. Fehlerhaft gepflegte Katalogmetadaten können nicht vollständig erkannt werden. Version und Laufzeit stehen beim Kandidaten. Ein unbekanntes Veröffentlichungsjahr bleibt unbekannt.

## Laden und Autoplay

Eine Suche lädt noch kein Audio herunter. Einzelne Titel können **auf YouTube Music** geöffnet oder mit **Laden & einreihen** in den Hörraum übernommen werden.

**Autoplay / Radio starten** lädt den ersten Kandidaten und startet ihn im gewählten Hörraum, sobald Audio und Stream bereit sind. Desktop wählt dabei diesen PC als Audioausgabe; im Web gelten die bestehenden Geräte- und Mithör-Einstellungen. Der vorhandene Automix-Stil bleibt bestehen; die Reihenfolge wird vom Entdecken-Radio verwaltet. Der erste Titel ersetzt die bisherige Wiedergabe. Bereits manuell eingereihte Titel bleiben erhalten.

Es läuft nur ein Download gleichzeitig. Höchstens zwei noch ausstehende Titel werden vorausgeladen. Während Pause werden keine weiteren Downloads begonnen. Bei Bedarf holt das Radio weitere Vorschläge zum letzten Kandidaten. Downloadfehler werden angezeigt; andere Kandidaten können folgen. Wenn keine frischen Vorschläge übrig sind, endet das Nachladen mit einer Meldung.

**Autoplay stoppen** bricht den eigenen laufenden Download ab und beendet das Nachladen. Bereits gespeicherte/eingereihte Songs bleiben erhalten. Schließen des Entdecken-Fensters lässt das Radio laufen. Ein manueller Start einer anderen Quelle oder Wechsel des Reihenfolge-Modus beendet es. Nach einem App-/Server-Neustart startet kein neuer Discovery-Download ohne ausdrücklichen Start.

Die letzten 1.000 versuchten Video-IDs sowie Künstler-/Titel-Kombinationen bleiben lokal gespeichert und werden nicht erneut automatisch geladen. Suchbegriff, Modus, Jahreswahl und Musikvideo-Option werden gespeichert. Die letzte Suche/Radio-Auswahl wird nicht automatisch nach einem Neustart ausgeführt.

Downloads landen im konfigurierten Downloadordner und in der Playlist **Cratebase Downloads**. Gemeinsame Hörraumeinträge verwenden die bestehende Shared-Collection-Kopie. Das Audio wird für diesen Modus möglichst im verfügbaren Audioformat erhalten (z. B. Opus/M4A), statt es grundsätzlich in MP3 umzuwandeln. Die Quelle bestimmt die tatsächliche Qualität; eine hohe Web-Stream-Bitrate stellt verlorene Information nicht wieder her.

## Laufzeit und Grenzen

Die verwaltete Python-Laufzeit installiert beim ersten Aufruf `ytmusicapi==1.12.4`. Keine manuelle Python-Installation, Spotify-Zugangsdaten oder YouTube-Cookies nötig. Die Schnittstelle ist inoffiziell und kann bei Änderungen durch YouTube ausfallen. Netzwerkabfragen und Downloads laufen außerhalb des Audiopfads; Anfragen, Ergebnismengen und Wartezeiten sind begrenzt. Es werden nur die vorhandenen Zugriffsrechte genutzt; nicht verfügbare oder zugriffsbeschränkte Inhalte ergeben einen Fehler.

Tests: `--music-discovery-checks` für HTTP-Rechte, Such-/Download-Trennung, Queue-Limit, Pause, Stop, gespeicherte Wiederholungssperre und Quellenwechsel. `--recorder-checks` umfasst Desktop-Bedienung und gespeicherte Optionen. `tests/music_discovery_test.py` prüft Katalog-/Video-Grenzen, Seed-Ausschluss und Jahresdaten ohne Netz. `--music-discovery-live-checks` fragt den echten Katalog ab und lädt das bestehende öffentliche Testaudio in `artifacts/music-discovery/live-audio`; alternative Testquelle über `CRATEBASE_TEST_DOWNLOAD_URL`.

Referenzen: [ytmusicapi Song-Suche](https://ytmusicapi.readthedocs.io/en/stable/reference/search.html), [Playlist-Metadaten](https://ytmusicapi.readthedocs.io/en/stable/reference/playlists.html), [Radio-Vorschläge](https://ytmusicapi.readthedocs.io/en/stable/reference/watch.html).
