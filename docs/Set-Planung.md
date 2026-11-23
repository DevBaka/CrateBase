# Set-Planung und Tracklist-Generator

Im Set-Workspace links eine Playlist, Collection oder einen Ordner wählen. **Quelle als Set analysieren** erstellt einen separaten Plan, analysiert die Audiodateien und sucht eine Reihenfolge. Quellplaylisten und Traktor-Cues werden nicht verändert. **Phrasen analysieren** behält die aktuelle Reihenfolge; **Set analysieren & ordnen** bewertet zusätzlich BPM, harmonische Kompatibilität, Genre und die Bassenergie am Anfang/Ende der Tracks. Passt nicht die gesamte Auswahl zu den eingestellten BPM-/Genre-Grenzen, wird keine verkürzte Reihenfolge still übernommen.

Die Analyse verwendet dreibandige Audioenergie, Änderungen zwischen benachbarten Takten und Bassabfälle vor Strukturwechseln. 8/16/32-Takt-Positionen sind zusätzliche Kandidaten, keine feste Annahme. BPM müssen vorhanden sein. Importierte Grid-Marker werden bevorzugt; sonst wird die Beatphase aus Basstransienten geschätzt. Ohne vorgegebenes Downbeat-Raster ist die Taktphase unsicher, insbesondere bei Auftakten, Breakbeats und wechselndem Tempo. Das ist eine korrigierbare Heuristik, keine garantierte Drop-/Vocal-Erkennung.

Übergänge verwenden bis zu 16 Takte Überblendung mit kurzem Basswechsel. Ein Strukturwechsel im nächsten Track wird möglichst zum Basswechsel ausgerichtet. Der blaue **In**-Marker ist der Einstieg beim vorherigen Übergang; **Start/Bass/Out** gehören zum späteren Ausstieg dieses Tracks. Damit kann ein Track einen unabhängigen Einstieg und Ausstieg haben.

Die große Waveform lässt sich per Mausrad oder +/− zoomen. Die kleine Gesamtübersicht zeigt den Ausschnitt; ein Klick navigiert und spult. Marker an Linie oder Griff ziehen; **Beat-Raster** schaltet das Einrasten ein/aus. Sekundenwerte bleiben verfügbar. Bei kleinen Fenstern sind die Deckbereiche scrollbar. **Übergang rendern & vorhören** erzeugt eine lokale Vorschau mit Tempoanpassung von B an A, Basswechsel bei 180 Hz und Limiter. Es werden keine Musikdateien überschrieben. Die Vorschau ist ein offline gerenderter Zweitrack-Übergang, kein kompletter Mehrdeck-Mixer.

Unter **Tracklist-Generator · Prompt, Referenzsets & Regeln** Stil, Genres, Stimmung oder eine Genre-Reise eingeben und **Prompt → Trackliste** wählen. Bei aktivierter Online-Recherche werden öffentliche Set-Beschreibungen gesucht, nicht die Set-Audios heruntergeladen oder angehört. Nur Tracks aus der gewählten eigenen Quelle werden vorgeschlagen. Artist und Titel müssen gemeinsam in einer Referenzzeile vorkommen, damit die App einen belegten Treffer ausweist; URL und Zeile erscheinen im Plan. Unterschiedliche Schreibweisen können Treffer verhindern. Fehlende Belege sind ausdrücklich als Metadatenvorschläge markiert.

Das lokale Modell bekommt passende Referenzzeilen mit ihrer Reihenfolge und kann Abschnitte verschiedener Sets kombinieren. Genre/BPM-Grenzen bleiben verbindlich. **Übergänge anschließend analysieren** verbindet den Vorschlag mit der lokalen Audioanalyse. Rechercheausfälle verhindern lokale Vorschläge nicht; ohne abrufbare Tracklisten werden keine Referenzbelege erfunden. Ein neues Set ersetzt den vorher gespeicherten Plan nicht.

Analysedaten und hochauflösende RGB-Waveforms liegen ausschließlich im Cratebase-Zustand/Cache. Analysen werden anhand von Dateiänderungszeit, Größe, BPM und Grid wiederverwendet. Der erste Durchlauf dekodiert die gewählten Dateien und kann bei großen Playlisten dauern; der Auftrag ist abbrechbar.

Prüfung: `--phrase-checks`, `--phrase-audio-checks`, `--planning-checks`, `--planning-ui-checks`, `--planning-native-playback-checks`, `--planning-phrase-ui-checks` im Integrationstest-Projekt. Die automatischen Strukturtests verwenden kontrollierte Testsignale; eine musikalische Hörabnahme mit unterschiedlichen realen Club-Tracks bleibt erforderlich.

Die Set-Prüfung weist auf nicht renderbare Überlappungen, zu kurze Nachfolger, zu große Tempoanpassungen und unbeabsichtigte Dreifachüberlappungen hin. Mit **Nächsten Prüfpunkt öffnen** springst du durch diese Stellen und durch unsichere Audio-Vorschläge. Die angezeigte geplante Laufzeit ist eine Näherung aus Einstiegs- und Übergangspositionen. Reine 8/16/32-Takt-Rasterkandidaten gelten nicht als nachgewiesene Strukturwechsel.

## Desktop-Energieverlauf und durchgehende Vorschau (19.11.2026)

Der Energieverlauf steht direkt über den Decks: ausgewogen, durchgehend steigern,
aufbauen/abbauen oder abwechslungsreiche Wellen. Die Auswahl bleibt je Set
gespeichert. Die Energieentscheidung nutzt die eigenen Bewertungen 1–5; fehlende
Bewertungen werden als unbekannt ausgewiesen und nicht aus Lautstärke erraten.
Die Audio-Reihenfolge behält auch nicht kompatible ausgewählte Tracks; BPM-/Genre-
Grenzen und Key-/Energiesprünge bleiben in den Übergangshinweisen sichtbar.

„Beat 1 hier“ setzt die aktuelle Abspielposition als eigenen Planungs-Beatanker;
±10 ms korrigiert diesen fein. Der Wert bleibt separat von importierten Cues und
wird bei erneuter Phrasenanalyse verwendet. Traktor-/VirtualDJ-Cues bleiben erhalten.

„Set durchgehend vorhören · festes Tempo“ erzeugt eine lokale verlustfreie
FLAC-Vorschau aus Trackabschnitten und den geplanten Basswechseln. Alle Abschnitte
werden auf das Tempo des ersten Tracks angepasst; bereits eingeblendete Intros
werden beim nächsten Abschnitt nicht erneut gespielt. Ungeplante Standardmarker
werden zuerst analysiert. Technisch ungültige Marker, Dreifachüberblendungen oder
zu große Tempoanpassungen müssen korrigiert werden. Die Erstellung ist abbrechbar;
nur vollständige Vorschauen werden veröffentlicht. Das ist keine Live-Deck-Engine:
Pitch-Bend, gemeinsame Web-Decks, Vocalerkennung und Lautheitsabgleich sind weiterhin
offen. Der Desktop-Renderer verwendet nun ebenfalls komplementäre Bass-/Hochanteile.


## Auto-Shuffle, Hörhistorie und Vorsortierung

Auto-Shuffle verwendet die aktive Quelle einschließlich Unterordnern, nicht nur die
aktuell geladene Tabellenseite. Wünsche und Ausschlüsse sind derzeit Suchbegriffe
(kommagetrennte Alternativen), keine freie LLM-Unterhaltung. Club-only und Trash
überspringen sind zuschaltbar. Ein Durchlauf wiederholt keine Track-ID. Normales
Abspielen oder Shuffle stoppen beendet die automatische Fortsetzung.

Tatsächliche Trackstarts werden dauerhaft in Hörhistorien gespeichert; auch kurze
Anspielvorgänge können enthalten sein. Eine Historie lässt sich unter „Cratebase
Sessions“ als normale Playlist speichern. Für Traktor anschließend NML exportieren.
Die Club Collection schränkt bereits selbst auf Club-Markierungen ein; ein zusätzlich
übernommener Club-Filter wird dort entfernt. Andere Filter bleiben aktiv.

„KI-Vorsortierung“ verarbeitet ausgewählte, sonst aktuell geladene Tracks mit dem
lokalen Modell. Kategorien werden aus Genre-/Pfadstruktur und Playlistordnern
vorgeschlagen und können bearbeitet werden. Die KI beurteilt Metadaten, nicht Audio.
Nur ausdrücklich markierte Vorschläge werden als neue Genre-Playliststruktur
übernommen. Originaldateien und Tags bleiben unverändert. Die gesamte Sammlung
wird damit nicht ungefragt klassifiziert oder physisch verschoben.
