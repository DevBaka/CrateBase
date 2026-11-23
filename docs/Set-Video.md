# Set-Video gestalten

**Video schneiden & gestalten …** im History-/Tracklist-Fenster oder Thumbnail-Creator öffnet den Videoeditor. Bestätigte History-Treffer werden mit ihren Start-/Endzeiten übernommen; vom Thumbnail-Creator wird die vorhandene Kapitel-Tracklist eingelesen. Bei manuellen Kapiteln reicht die Anzeige bis zum nächsten Track. Zeiten bleiben beim Bearbeiten auf die Originalaufnahme bezogen.

## Schnitt und Ausgabe

Video wählen, **Länge laden**, Start/Ende setzen. Fade-in blendet das Bild ein, Fade-out zu Schwarz. Musik-Fades sind separat zuschaltbar. Exportiert wird eine neue MP4 mit H.264, 1080p bei erhaltenem Seitenverhältnis, ursprünglicher Framerate und AAC 320 kbit/s. Das ist ein Anfang-/Endschnitt; automatische inhaltliche Schnitte und eine Mehrclip-Montage sind nicht enthalten.

Optional eine separate saubere Musikspur wählen. Ohne diese wird die erste Audiospur des Videos verwendet. **Musikversatz** bedeutet: Audioposition = Videoposition + eingetragene Sekunden. Der Export prüft, ob die saubere Spur den gewählten Bereich vollständig abdeckt. Die Mikrofon-Vergleichsspur wird ausschließlich analysiert, nie automatisch im Export verwendet. Enthält das gewählte Video selbst Mikrofonton, braucht es entsprechend die separate saubere Spur, um diesen zu ersetzen.

Die Endcard liegt in den letzten eingestellten Sekunden und enthält editierbaren Text sowie zwei grafische Platzhalter. Sie überlagert das weiterlaufende Set und wird mit dem Video schwarz ausgeblendet. Klickbare YouTube-Links/Abonnieren-Endscreen-Elemente werden anschließend in YouTube Studio angelegt. Die lautlose Abo-Erinnerung ist eine animierte Text-Einblendung mit einstellbarem Text und Zeitpunkt relativ zum Schnittbeginn; keine Audioeffekte werden ergänzt.

## Tracktexte

Trackanzeige ein-/ausschalten, Zeiten, Artist und Titel bearbeiten; Position, Schriftfamilie und Schriftgröße sind einstellbar. Überlappende Trackintervalle werden übereinander angeordnet, damit etwa Mashups sichtbar bleiben. Die History-Erkennung bleibt eine Grundlage zur Prüfung, kein Nachweis fehlerfreier Einsatzzeiten.

**Titel bereinigen** entfernt Audio-Endungen und HTTP-/www-URLs. Zusätzliche Begriffe oder Dienste-Domains in das Feld „Zusätzlich entfernen“ eintragen, je eine Zeile. Mix-/Remixbezeichnungen bleiben erhalten. Originaltitel und bereits gesicherte Artist-Texte können wiederhergestellt werden. **Tracklist für Schnitt kopieren** liefert die bearbeiteten Titel mit Zeitstempeln relativ zum exportierten Ausschnitt. Änderungen betreffen nur das Videoprojekt, nicht die Library oder Musikdateien.

## Sprechblasen und vermutete Mikrofonstellen

Sprechblasen manuell anlegen oder zwei Audiospuren vergleichen. Text, Original-Start/Ende, X/Y in Prozent und Stil sind editierbar. Stile: `Hell`, `Dunkel`, `Neon`, `Gedanke`. Das Gesicht wird nicht automatisch lokalisiert; die Position wird manuell gewählt. Texte sind auf 220 Zeichen begrenzt und werden umgebrochen. Leere oder abgewählte Blasen erscheinen nicht.

Der Spurenvergleich verwendet die saubere Musikspur (ansonsten Video-Audio) und eine Aufnahme mit Musik + Mikrofon. Beide müssen zeitlich zueinander passen. **Mikrofonspurversatz**: Position in der Mikrofonaufnahme = Position in der sauberen Aufnahme + Wert. Ein Audiovergleich entfernt korrelierte Musik rechnerisch pro kurzem Fenster, einschließlich unterschiedlichem Musikpegel/Ducking, und sucht zusätzliche Energie. Die Verarbeitung erfolgt lokal mit begrenzten PCM-Puffern.

Die Ergebnisse sind **unbestätigte, leere und abgewählte Vorschläge**. Aufnahmeversatz, Clock-Drift, unterschiedliche Effekte, Encoder oder verschiedene Musikmischungen können Fehlalarme erzeugen. Bei sehr großem abweichendem Anteil erscheint ein Hinweis. Es gibt noch keine automatische Versatzschätzung, Spracherkennung/Transkription oder Erkennung eines Mikrofons in der Hand im Videobild. **Stelle im Original ansehen** hilft beim Prüfen; danach Text eingeben und Checkbox setzen. Diese Funktion kann nicht aus der reinen Musikspur rekonstruieren, was gesprochen wurde.

## Vorschau und Projekt

Die 12-Sekunden-Vorschau ab einer Originalsekunde wird tatsächlich gerendert und lässt sich im eingebauten Video-/Pop-out-Player ansehen. Zeiten und Einblendungen werden auf den Ausschnitt verschoben. Ein-/Ausblendungen werden bei Vorschauen mitten in einem Fade näherungsweise wiedergegeben; der vollständige Export verwendet die kompletten eingestellten Fade-Zeiten.

Projekte mit Texten/Zeiten/Positionen und lokalen Dateiverweisen als JSON speichern und wieder öffnen. MP4-Exporte laufen mit Fortschritt und Abbruch. Erst ein abgeschlossener Render ersetzt eine vorhandene Zieldatei. Die Originalaufnahme darf nicht als Exportziel verwendet werden. Temporäre Renderdaten liegen im Cratebase-Datenordner, Vorschaudateien werden dort behalten.

Technik: lokale FFmpeg-Version mit libass und libx264 nötig; die mit Cratebase eingerichtete Version wurde getestet. [FFmpeg-Filterdokumentation](https://ffmpeg.org/ffmpeg-filters.html).

Automatische Prüfung: `--set-video-checks` (echtes Rendern, Schnitt, Text-Escaping, Quellenintegrität, Abbruch, kontrollierte Audio-Differenzen), `--set-video-ui-checks` (Titelbearbeitung und Projektwerte). Reale Twitch-Aufnahmen mit separater Mic-Spur müssen zusätzlich musikalisch/visuell geprüft werden.
