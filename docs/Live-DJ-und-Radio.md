# Live DJ / Radio Studio

Weitere Korrektur vom 24.11.2026: Timing-Tasten und gezogene Player-Marker
ändern zunächst einen sofort sichtbaren lokalen Entwurf. Erst „Timing übernehmen“
sendet alle Änderungen gemeinsam zum Audio-Render. Während dieser Vorbereitung
bleiben die dekodierten Waveforms sichtbar; ein neuer Render desselben Trackpaars
setzt den Zoom nicht zurück. Das ist kein kontinuierliches Live-Pitch-Bend.

Der direkte Kick-Vergleich prüft jetzt überlappende Abschnitte im Abstand von
höchstens sechs Sekunden statt nur Anfang/Mitte/Ende. Schwache Offbeat-Attacken
werden nicht mehr durch eine Wurzel gegenüber dominanten Kicks angehoben.
Die Arrangementplanung berücksichtigt gemessene Kick-Rückkehrpunkte unabhängig
vom geschätzten Vier-Takt-Raster. Ein bloßer Energiegleichstand an einem
Rasterpunkt reicht nicht mehr zur automatischen Freigabe. Innerhalb belegter
Intro-/Outro-Fenster bis 90 Sekunden erhalten längere Übergänge mehr Gewicht.
Timing-Nachweise werden als private `.flac.plan.json` neben dem Mix-Cache
aufbewahrt, damit ein bereits vergangener Übergang untersuchbar bleibt.

Korrektur vom 24.11.2026: Automatisch geplante Stem-Übergänge vergleichen die
Kick-Anschläge beider Spuren direkt am Anfang, in der Mitte und am Ende der
Überlappung, einschließlich der Tempoabbildung. Ein zuverlässiger konstanter
Versatz korrigiert den Einstieg von B; mehr als 15 ms Drift oder mehr als 8 ms
Restversatz verhindern die automatische Freigabe. Zwei für sich regelmäßige
Raster gelten allein nicht mehr als Nachweis für gemeinsamen Sync.
Beim Beispiel „Bring Some Acid → Vamos!“ wurde der Einstieg um rund -116 ms
korrigiert; der anschließende Onset-Vergleich ergab rund -1 ms Restversatz und
5 ms Drift. Das belegt keine zuverlässige Phrasenerkennung für beliebige Songs.

B erreicht oberhalb der 300-Hz-Weiche nach einem klickfreien 80-ms-Einstieg
seinen normalen Pegel, statt über den gesamten Mix langsam lauter zu werden.
A bleibt dort bis zum Basswechsel auf Pegel und wird erst danach ausgeblendet.
Die Frequenzweiche verwendet zwölfte Ordnung; der gerenderte Spektraltest prüft
weiterhin die getrennte Unterdrückung der Bassanteile vor und nach dem Wechsel.

Stand der Audiokorrektur vom 27.11.2026: Der Basswechsel verwendet eine echte
300-Hz-Frequenzweiche, die auch den oberen Kick-/Basskörper erfasst. Die frühere
180-Hz-Grenze ließ dort zu viel von beiden Spuren gleichzeitig durch.
Vor dem Wechsel ist der Bass von B abgesenkt, danach der
von A. Genreabhängige Überlappung aktiviert keinen sanften Basswechsel mehr;
dieser muss ausdrücklich ausgewählt werden. Ein gerenderter Spektraltest prüft
die Unterdrückung beider Bassanteile getrennt.
Die normale Bassübergabe dauert einen Beat, ausdrücklich sanftes Mischen vier
Beats. Die linearen Basskurven ergänzen sich ohne zusätzliche Pegelanhebung;
am Basswechsel-Marker ist die Übergabe abgeschlossen. Danach bleiben bei jedem
automatisch freigegebenen Vorschlag mindestens vier Takte zum Ausfaden von A.
Ein später Kick-Rückkehrpunkt darf diesen Abstand nicht verdrängen. Die Planung
vergrößert den gemeinsamen Lauf, wählt einen früheren belegten Wechsel oder
sperrt den Vorschlag, wenn kein passendes Fenster verfügbar ist.

Weitere Korrektur vom 27.11.2026: Eine Korrelation über den ganzen Übergang
berechtigt nicht mehr allein zur automatischen Freigabe. Dafür sind zuverlässige
einzelne Kick-Ereignisse einschließlich des Einstiegs erforderlich. Beide Spuren
brauchen am Mixstart vier Takte Kick-Basis; ein längerer Break vor der Bassübergabe
wird ausgeschlossen. Kurze Fills bis vier Beats bleiben zulässig. B braucht bei
der Bassübergabe eine stabile Kick-Folge und ausreichende tiefe Energie relativ
zur eigenen Trackanalyse. Das ersetzt noch keinen Lautheitsabgleich.

Der native Live-Eingang verwendet 500 ms VLC-Cache und bis zu zwei Sekunden
PCM-Vorlauf. Sein eigener Decoder läuft mit erhöhter Prozesspriorität, damit
Hintergrundanalysen ihn weniger leicht verdrängen. Das vergrößert den Schutz vor
kurzen Lastspitzen und kann die Reaktionszeit erhöhen; es garantiert keine
störungsfreie Wiedergabe auf jedem Audiointerface oder Netzwerk.

Die Einstiegsprüfung behandelt auch Kicks unmittelbar am Dateianfang sowie
Anschläge wenige Millisekunden vor einem gerundeten Marker. Sie darf diese
Messpunkte nicht wegen fehlender Vorgängersamples oder einer Fenstergrenze
verwerfen. Die Grenzen für tatsächlichen Versatz und Drift bleiben erhalten.
Bei verworfenen Kandidaten wird eine noch laufende Vorbereitung zusätzlicher
Streaming-Qualitäten abgebrochen, bevor die nächste Alternative geprüft wird.
Im Desktop zeigt die laufende Suche Kandidatennummer und verstrichene Zeit.

Die Vorbereitung trennt nun Prüfung und Audio-Render: Ein gesperrter Kandidat
liefert Plan und Waveforms, aber keine vollständige Mixdatei. Erst explizites
Vorhören oder Freigeben rendert diesen Vorschlag. Währenddessen bleibt die
Raumsteuerung ansprechbar; automatische Kandidatenwechsel ersetzen eine gerade
ausdrücklich freigegebene Vorbereitung nicht.

Einzelne Stem-Analysefenster werden anhand von Dateipfad, Größe, Änderungszeit
und Zeitfenster wiederverwendet. Bei weiteren Kandidaten muss die unveränderte
Ausgangsspur nicht erneut getrennt werden. Im kontinuierlichen Radio-/Desktoppfad
entfällt außerdem das Vorbereiten von vier MP3-Versionen beider Dateien. Der alte
Einzeldatei-Streamingpfad bereitet diese weiterhin vor.

Eine fertige Mixdatei ersetzt die laufende Originaldatei erst am Mixstart.
Dieser Quellenwechsel und der spätere Wechsel zu B werden vorausgeplant; der
Decoder der nächsten Quelle wird vor der Grenze geöffnet. Auch vorhandene
Library-Dauern werden gegen die Dateidauer geprüft, statt gerundete Sekunden
als samplegenauen Dateiende-Zeitpunkt zu behandeln.

Bei lokaler Desktop-Ausgabe folgen Haupt-Waveform und beide Übergangsmarker
derselben nativen VLC-Wiedergabeuhr. Deren Zeitstempel wird über den virtuellen
PCM-Zeitstrahl auf die aktuelle Songposition abgebildet. Ein älterer Raum-Poll
setzt den lokalen Abspielstrich dadurch nicht zurück. Ohne lokalen Audiotakt
bleibt die hochgerechnete Raumposition der Rückfall. Das ist keine pauschale
Beat-Korrektur und keine Messung der zusätzlichen Latenz eines Audiointerfaces.

Die Anzeige trennt Struktur-Schätzung und lokal geprüften Beat-Sync. Die Analyse
verwendet die tatsächlich dekodierte Audiodauer und lokale Kick-Hüllkurven.
Automatische Drum-Stem-Prüfung hat ein Zeitbudget von 60 Sekunden; fehlende,
mehrdeutige oder zu langsame Analyse erfordert eine ausdrückliche Freigabe.
Eine frühere Freigabe gilt nicht für einen neu vorbereiteten Übergang.
Ohne Freigabe läuft normale Wiedergabe statt einer unsicheren Überblendung.
Das ist weiterhin kein nachgewiesen clubtauglicher Autopilot: Takt-/Phrasenanfänge
können mehrdeutig bleiben, und konstante Tempoanpassung korrigiert keine laufend
schwankenden Tempi. Kontinuierliches Pitch-Bend und dynamisches Warping fehlen.

Die Tempoanpassung nutzt Rubber Band mit Transientenerhaltung. Der Audiotest
prüft die tatsächlichen Impulspositionen zweier unterschiedlich schneller Spuren
nach dem Rendern (unter 5 ms Versatz und unter 5 ms Streuung im Test).
Die Intro-/Outro-Bewertung unterscheidet relative spektrale Dichte von einer
reinen Lautstärkeabnahme. Ein bereits bestätigtes Eingangs-Raster wird nach der
Übergabe für denselben Track als Ausgangsraster weitergeführt. Ein Web-Test
prüft zwei unmittelbar aufeinanderfolgende Übergaben bis zum dritten Track.
Gesperrte Übergänge erscheinen als „Sync/Übergang muss geprüft und freigegeben
werden“; sie werden nicht mehr fälschlich als verspätete Analyse bezeichnet.

Wiedergabemodi: Der Player-Schalter durchläuft **Der Reihe nach → Zufällig →
DJ-Automatik → Der Reihe nach**. Nur DJ-Automatik wählt Folgetracks nach BPM/Key;
eingeschaltete Übergänge verändern eine ausdrücklich gewählte Listenreihenfolge
nicht. Ein Library-Doppelklick darf auch einen bereits hörbaren Mix durch den
ausgewählten Track ersetzen. Stil und Quellenauswahl werden gemeinsam gesetzt.

Die Studio- und Web-DJ-Regeln erlauben **Überlappung: Genre / 8 / 16 / 32 Takte**.
Mit „DJ-Regeln anwenden“ speichern. Eine feste Vorgabe wird bei einem zu kurzen
Intro/Outro nicht heimlich verkürzt abgespielt, sondern benötigt eine Freigabe.
Während der Analyse eines neuen Trackpaars werden alte Waveforms und Marker
entfernt. Ungespeicherte Marker des vorherigen Paars halten die neue Anzeige
nicht mehr fest. Das ersetzt keine musikalische Hörprüfung.

Stem-Arrangementplanung: Die automatische Länge bewertet Intro und Outro gemeinsam
in 8-Takt-Schritten bis maximal 90 Sekunden. Sie vergleicht Drum-/Bassenergie,
Abbau der Ausgangsspur und gleichzeitige Vocalaktivität. Der Basswechsel wird auf
einer 4-Takt-Grenze anhand der Energieübernahme und gegebenenfalls Kick-Rückkehr
nach einem Break gewählt, nicht pauschal auf der Mitte. Ohne geeigneten Kandidaten
oder bestätigten Kick-Sync bleibt die Freigabe nötig. Die Einstiegskick und erkannte
Kick-Rückkehrpunkte werden in B markiert. Die Texte zeigen Beats und Takte gemeinsam:
32/64/128 Beats entsprechen 8/16/32 Takten im 4/4-Raster. Das ist eine messwertbasierte
Planung mit lokaler Stem-KI; sie beweist keine perfekte Phrasen- oder Vocalerkennung.

Im DJ-Modus zeigt der untere Desktop-Player zusätzlich zwei synchron skalierte
Detail-Waveforms des tatsächlich vorbereiteten Übergangs. Die bisherige Waveform
bleibt als kleine Gesamtübersicht erhalten. Mixstart, Basswechsel, Fade-out und
B-Einstieg sind vor dem Übergang verschiebbar. Mausrad zoomt am Zeiger; Ziehen
rastet auf Beats, mit Shift wird frei verschoben. 1/5/10-ms-Tasten lassen sich
gedrückt halten. Sie ändern Marker, nicht die laufende Geschwindigkeit. Änderungen
werden nach kurzer Pause zusammengefasst gespeichert und neu gerendert. Ab fünf
Sekunden vor dem Übergang ist der Mix geschützt; dies ist kein Live-Pitch-Bend.
Verschiedene Tracklängen behalten dieselbe zeitliche Skalierung. Die Millisekunden-
Schritte sind Markerpräzision, keine Behauptung einer ebenso feinen Audioanalyse.

Ungeeignete automatische Kandidaten werden im DJ-Modus durch bis zu drei andere
Kandidaten aus derselben Quelle mit denselben Such-/Filterregeln ersetzt.
Reihenfolge- und Zufallsmodus behalten ihre eigene Auswahlsemantik. Verworfene
Dateien werden nicht gelöscht, getaggt oder aus Playlisten entfernt. Manuelle
Warteschlangeneinträge werden höchstens nach hinten verschoben. Bereits freigegebene
oder manuell korrigierte Mixe werden nicht automatisch ersetzt. Bei erschöpften
Alternativen bleibt eine sichtbare Prüfmeldung; das garantiert keinen sicheren Mix.

Vorschlag und Wiedergabe sind getrennt: Ein nicht freigegebener Mix erhält einen
auffälligen gelben Status „NUR VORSCHLAG · GESPERRT“. Seine B-Wiedergabelinie läuft
nicht mit. Erst ein in der Raumwiedergabe aktivierter Plan ist als freigegeben bzw.
aktiv gekennzeichnet. Eine bewusste manuelle Freigabe ist vor dem Startfenster
direkt im Player möglich; sie gilt nur für den angezeigten Plan.

Der Desktop startet lokale Raumdateien mit der nativen Startposition, statt erst
stumm zu laden und auf den nächsten Poll zum Seeken zu warten. Ein nativer Test
prüft dazu die ersten dekodierten Audiopuffer. Dies reduziert eine vermeidbare
Ladepause, ist aber keine Zusicherung einer samplegenau lückenlosen Audio-Engine.
Ein gesperrter Vorschlag bleibt gesperrt: Dann endet A regulär und B beginnt bei 0.

Expliziter Library-Doppelklick: Bei fehlender Datei wird genau dieser Eintrag
markiert und gemeldet, nicht durch andere Tabellenzeilen ersetzt. Ein eindeutig
erreichbarer Eintrag derselben Version innerhalb der ausgewählten Quelle und
Filter kann verwendet werden: Artist, vollständiger Titel inklusive Remix, Dauer,
Format und bekannte Größen/Fingerabdrücke werden geprüft. Ein vorhandener SHA-256
wird gegen die tatsächlichen Kandidatenbytes geprüft. Ohne Hash und bei mehreren
passenden erreichbaren Einträgen wird nicht geraten. Der Ersatzpfad wird angezeigt;
es werden keine Dateien, Tags, Playlist-Zuordnungen oder Originalpfade umgeschrieben.
Die automatische Fortsetzung darf fehlende Dateien weiterhin überspringen.

Für den angemeldeten Eigentümer darf eine veraltete Dateireferenz auch eine
vorhandene Version außerhalb ihres früheren physischen Ordners wiederfinden.
Quelle und Filter werden dabei am ursprünglich ausgewählten Collection-Eintrag
validiert. Die native Wiedergabe prüft die Zuordnung erneut und setzt die Suche
nach Folgetracks anhand der ursprünglichen Quelle fort. Das gilt auch für die
native Reihenfolge-, Shuffle- und DJ-Fortsetzung (begrenzt auf acht Wiederfinde-
Versuche pro Auswahl). Normale Peer-Ordnerfreigaben werden dadurch nicht erweitert.
Mehrere FLAC-Kopien können als dieselbe Audioversion erkannt werden, wenn ihre
gespeicherten PCM-MD5-Prüfsummen und Audioformatdaten übereinstimmen; Tag-/Dateigrößen
dürfen sich unterscheiden. Grundlage: [FLAC STREAMINFO](https://xiph.org/flac/documentation_format_overview.html).
Abweichende oder fehlende Fingerabdrücke bleiben bei mehreren Kandidaten mehrdeutig.

Im Workspace-Menü neben dem Logo **Live DJ / Radio Studio** öffnen. Das Studio
bleibt als eigenes Fenster neben der Library stehen. In der Library eine Quelle
(Ordner, übergeordneter Ordner, Collection oder Playlist), Suche und Filter wählen.
Einen Track auswählen und im Studio **Gewählte Library-Quelle starten** klicken.
Dieser erste Start aktiviert zugleich **Automix bei Library-Doppelklick**.
Alternativ den Schalter direkt einschalten. Aktivierung, Hörraum und Stil bleiben
gespeichert; weitere Doppelklicks in der Library übernehmen die jeweilige Quelle
einschließlich Suche und Filter in den DJ-Modus, auch bei geschlossenem Studio.
Ein Programmneustart startet dabei keine Musik automatisch. **Solo / Raum
verlassen** deaktiviert die automatische Umleitung; im Studio lässt sie sich
wieder einschalten.
Der Desktop wird Programmausgang des gewählten Hörraums. Teilnehmer im Web hören
denselben vorbereiteten Musikübergang.

**Genre / Phrasen** verwendet bei House/Techno normalerweise 32 Takte gemeinsamen
Lauf, bei Hardstyle, Hands Up, Big Room und Melbourne Bounce 16 Takte. Der schnelle
Basswechsel liegt innerhalb dieser Überlappung. **Sanfter Basswechsel** erlaubt
eine Bassübergabe über vier Beats innerhalb des gemeinsamen Laufs. Bei kurzen Tracks oder spätem
Einschalten wird die Überlappung verkürzt; ohne gültiges zukünftiges Phrasenpaar
bleibt die normale Wiedergabe aktiv. Die automatische Auswahl ist auf Intro/Outro
beschränkt: B beginnt am ersten vollständigen Takt nach führender Stille, A endet
im letzten Viertel. Ein deutlicher Energieanstieg am Intro-Ende verkürzt den Blend;
starke Drops im Trackinneren werden nicht als alternative Einstiege gewählt.

Die Audioanalyse wertet Bass-Anstiege und Änderungen der drei Energie-Bänder aus.
Kleine Rundungsfehler im BPM-Wert werden über wiederkehrende Bass-Anstiege geprüft.
Das ersetzt keine professionelle Vocal-Separation: dichte überlappende Mitten
erzeugen eine Warnung für mögliche Vocal-/Melodiekollisionen. Tonart und bewertete
Energie fließen in die Auswahl ein. Nicht bewertete Energie wird nicht als sichere
Audioanalyse ausgegeben. Originaldateien und Traktor-Cues bleiben unangetastet.

**Stem-Vocalcheck** ergänzt optional eine echte Demucs-Voranalyse der geplanten
beiden Übergangsfenster. Er nutzt die vorhandene private CUDA-/Stem-Laufzeit,
arbeitet außerhalb von Audio-/UI-Thread und hat ein gemeinsames 60-Sekunden-Budget.
Die vier Stem-Energieverläufe werden unter `%LOCALAPPDATA%\Cratebase\live-analysis`
gespeichert; temporäre Audioausschnitte werden dort wieder entfernt. Kein Schreiben
in Musik- oder Traktor-Verzeichnisse. Fehlende Laufzeit, Zeitüberschreitung oder
erkannte mögliche gleichzeitige Vocals verlangen eine Freigabe, statt ungeprüft
automatisch zu mischen. Mögliche Vocal-Bereiche erscheinen violett. Auch ein
Separation-Modell kann Synthesizer oder Übersprechen als Vocals einordnen.

Messung auf der RTX 3060 Ti: zwei 60-Sekunden-Testfenster benötigten im warmen
Lauf ca. 19 Sekunden einschließlich Dekodierung/Start. Kaltstart und konkurrierende
GPU-Last können wesentlich länger dauern. Bei zu wenig freiem VRAM wird abgebrochen.

Die Bass-Anstiege werden zusätzlich über mehrere Zeitfenster gegen das Raster
verglichen. Ein fester Versatz wird von zunehmendem Timing-Drift unterschieden.
Bei deutlichem Drift wird kein konstanter Sync erzwungen. **Timing B ±10 ms** ist
eine Korrektur des kommenden Einstiegs; automatisches Live-Pitch-Bend für variable
Tempi ist noch nicht implementiert.

Detail-Waveforms verwenden hochauflösende RGB-Analysedaten; vorhandene Traktor-
STRIPEs werden für die Gesamtübersicht geladen. Die Detailspuren behalten dieselbe
tempoangepasste Zeitskala beim Zoomen/Verschieben. Die RGB-Raster werden zwischen
Positionsupdates wiederverwendet; Raum-/Datenbankabfragen laufen außerhalb des UI-Threads.

Marker in den Detail-Waveforms ziehen; Mausrad zoomt, die kleine Gesamtübersicht
verschiebt den Ausschnitt. Marker rasten auf Beats ein; Shift erlaubt freies Ziehen.
**Beat 1 ±1 Beat** korrigiert die Taktphase. Danach **Marker übernehmen** und das neue
Rendering abwarten. Geänderte Marker gelten nicht rückwirkend für einen hörbar
laufenden Übergang. Neu eingereihte Wünsche werden während des laufenden Blends
hinter dem bereits gemischten Folgetrack platziert.

Für **Übergang vorhören** einen Kopfhörerausgang ausdrücklich auswählen. Dieser
muss vom Programmausgang getrennt sein. Die Vorschau läuft unabhängig vom Programm;
sie stoppt nach dem Übergang. Geräteausfall und tatsächliches Routing müssen am
eigenen Audiointerface geprüft werden.

**Unsichere Übergänge freigeben** hält warnungsbehaftete Vorschläge aus dem
Programmausgang zurück. Erst die Freigabe des aktuellen Vorschlags aktiviert ihn.
Wurde er ersetzt oder ist sein Start bereits vorbei, erfolgt keine nachträgliche
Überblendung. Ohne Freigabe läuft die normale Trackfortsetzung weiter.

Die lokale KI kann Musikwünsche innerhalb einer auf Quelle, Filter und BPM
begrenzten Vorauswahl beurteilen. Die Laufzeit und das Modell werden wie bisher
im Set-Planer unter **KI & Referenzen** eingerichtet. **Lokale KI-Vorauswahl**
arbeitet beim nächsten Trackwechsel im Hintergrund; eine spielbereite
Metadaten-Auswahl bleibt erhalten, falls das Modell fehlt, zu spät ist oder
fehlschlägt. Explizite manuelle Einträge werden von der KI nicht ersetzt.
Alternativ Vorschläge erzeugen, ansehen und einreihen. KI-IDs werden gegen die
Kandidaten und beim Einreihen erneut gegen die Quelle/Filter geprüft. Ein LLM
bestimmt keine millisekundengenauen Mixmarker und beweist keine Vocalfreiheit.

Der Energiezyklus (10–720 Minuten) steuert ausgewogene, steigende, auf-/abbauende
oder wechselnde Auswahl anhand der Bewertungen 1–5. Die Einstellungen werden pro
Hörraum gespeichert. Die Hörhistorie zeichnet tatsächlich gestartete Titel auf
und kann weiterhin als Playlist gespeichert werden.

**ON AIR** senkt die Musik auf diesem Desktop ab; Jingles lassen sich aus lokalen
Audiodateien als Pads laden und stoppen. Die aktuelle Masterlautstärke bleibt
erhalten. Mikrofon und Programmausgang z. B. in OBS bzw. am Audiointerface mischen.
Jingles und diese Absenkung werden derzeit **nicht** in den gemeinsamen Web- oder
Android-Stream eingemischt. Eine gesprochene KI-Moderation wird nicht erzeugt.

Übergänge werden vorgerendert. Die Desktop-Ausgabe behält dabei eine einzige
native PCM-Eingabe; Web und Android können eine fortlaufende MP3-Verbindung
behalten. Trackwechsel und das Bereitstellen eines Mixes ersetzen diese Verbindung
nicht. Die nächste Quelle wird vor dem Dateiende eingeplant, damit ein verspäteter
Raum-Poll nicht erst das Laden des nächsten Titels auslöst. Manuelles Springen oder
ein Raumwechsel erzeugt dagegen bewusst eine neue Audio-Session.

Die Tempoverarbeitung nutzt den privaten Rubber-Band-4.0.0-Prozessor im
Offline-Modus mit gemessenen Kick-Zeitankern, soweit beide Spuren diese liefern.
Das Setup prüft Download und Binärdateien gegen feste SHA-256-Werte; es benötigt
keine globale Installation. Lizenz und Herstellerhinweise liegen im privaten
Ordner `tools/rubberband-4.0.0`. Der vorherige FFmpeg-Rubber-Band-Filter arbeitet
im Echtzeitmodus und wird für diese vorbereiteten Mixe nicht mehr verwendet.

Die optionale Beat-/Downbeat-Erkennung wird über **Audioanalyse einrichten /
prüfen** vorbereitet. Beat This schlägt Zeitpunkte vor; die Freigabe stützt sich
zusätzlich auf die tatsächlichen Drum-Attacken. Zusätzliche Achtel im Modell und
eine echte Verschiebung im Audio werden getrennt geprüft. Ein sicherer Kick-Takt
ist allein weiterhin kein Beweis für eine musikalisch richtige Phrasengrenze.

Die Planung vergleicht Intro, Outro, Vocalaktivität und strukturelle Rückkehrpunkte
gemeinsam. Automatisch sind auch 24, 40 oder 48 Takte möglich, etwa wenn nach einem
längeren Intro noch einige Takte zum Ausfaden gebraucht werden. Die Genre-Vorgabe
bleibt eine Präferenz; zusätzliche Länge braucht passende Audioabschnitte. Im
DJ-Modus werden ungeeignete Kandidaten innerhalb derselben Quelle und Filter durch
Alternativen ersetzt. Ein nicht gespielter Vorschlag gilt dabei nicht als gehört.

Technische Prüfungen enthalten einen zweistündigen nativen Quellenwechseltest,
mehrere aufeinanderfolgende tatsächliche Web-Mixe und verzögerte Statusmeldungen.
Diese Tests ersetzen keinen Hörtest am Ziel-Audiointerface. LUFS-Abgleich und eine
allgemein zuverlässige Nachführung deutlich schwankender Tempi sind noch offen;
unsichere Raster werden weiterhin nicht automatisch freigegeben.

Prüfstand vom 26.11.2026: 15 echte benachbarte Trackpaare aus House, Electro,
Hands Up, Hardstyle, Techno und Hard Techno wurden analysiert und gerendert.
Elf bestehen die internen Kick-/Arrangementprüfungen, vier bleiben gesperrt.
Die Messwerte und drei geschnittene Hörproben liegen lokal unter
`artifacts/automix-review-20261126`. Die Messwerte sind keine Hörbewertung.
Bei unsicherem Sync sucht die DJ-Automatik weitere Kandidaten in derselben
Quelle; sie schaltet die Prüfung nicht ab, nur um einen Mix zu erzwingen.

Die Transportprüfung verwendet zusätzlich Dateien, die tatsächlich am
Übergabepunkt enden. Ohne vorgezogenes Laden weist der Kontrolltest einen
Audiomangel nach; mit eingeplanter Folgequelle bleibt der Audiovorlauf erhalten.
Ein separater Test führt fünf Titel mit vier Basswechseln über dieselbe
HTTP-Antwort aus und prüft MP3-Framezeit gegen die reale Laufzeit. Die echte
Mehrtrackprüfung lässt sich mit `--real-radio-sequence <Manifest> <Genre>` im
Integrationstestprogramm starten. Sie verwendet eine isolierte Datenbank und
liest die angegebenen Musikdateien ausschließlich als Audioquellen.

Quellen für Verfahren und Grenzen:
[NI: Phrase Mixing](https://www.native-instruments.com/blogs/blog/phrase-mixing),
[Digital DJ Tips: grundlegende Übergänge](https://www.digitaldjtips.com/rock-the-dancefloor/five-basic-dj-transitions/),
[Beat This](https://github.com/CPJKU/beat_this),
[Rubber Band: Offline-/Echtzeitmodus](https://www.breakfastquay.com/rubberband/code-doc/),
[FFmpeg-Filterimplementierung](https://github.com/FFmpeg/FFmpeg/blob/master/libavfilter/af_rubberband.c).

**OBS · Now-Playing-Link kopieren** erzeugt eine transparente Browserquelle für
den gewählten Studio-Hörraum. Sie zeigt Titel/Interpret aus dem Player-Zustand;
dafür wird kein Audio erneut erkannt. Der eigene Link erlaubt ausschließlich
Now-Playing-Metadaten und kann im Studio sofort widerrufen werden. Geheim halten;
nicht als öffentliche Stream-URL verteilen. Die Hörhistorie bleibt die Grundlage
für spätere Setlisten. Externe/unbekannte Audioquellen benötigen weiterhin den
gesonderten Erkennungsworkflow.
