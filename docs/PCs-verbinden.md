# Zwei Cratebase-PCs verbinden

Beide PCs brauchen diese neue Version. Der Assistent steht oben unter **PCs verbinden** sowie in **Collections & Collab → PCs verbinden · Assistent**.

## Baka: bereits erreichbaren Host verwenden

1. **Diesen PC als erreichbaren Host einrichten** wählen.
2. Als Anzeigename beispielsweise **Baka** eintragen.
3. Die bereits funktionierende Adresse eintragen, beispielsweise `http://devbaka-home.duckdns.org:5874/web/`. Der Assistent verwendet denselben Serverport. Eine weitere Router-Portfreigabe für den alten Direktfreigabe-Port ist dafür nicht nötig.
4. Die gewünschten Quellen anhaken: beispielsweise `M:\Musik`, persönliche Collection, Club Collection und **DJ-Library · Traktor / VirtualDJ inklusive Playlisten**. Die vorhandenen DJ-Playlists behalten ihre Hierarchie. Laufwerkswurzeln werden nicht angeboten.
5. **Host einrichten & Freigabelink erstellen**, anschließend **Freigabelink kopieren**.

Die Routerkonfiguration bleibt unter deiner Kontrolle. Der Assistent kann eine Adresse prüfen, aber keine Portfreigabe in einem fremden Router herstellen. Hier wird der schon erreichbare Host genutzt. Bei einer HTTPS-Adresse mit Reverseproxy muss dieser auch `/api/collab/`, `/relay/v1/` und `/share/` an denselben Cratebase-Server weiterleiten.

## MrsHetzer: über den vorhandenen Host verbinden

1. **Anderer PC ist erreichbar · diesen Host zum Verbinden nutzen** wählen.
2. Eigenen Anzeigenamen, beispielsweise **MrsHetzer**, eintragen.
3. Den vollständigen kopierten Freigabelink einfügen. Die nackte Webadresse allein enthält keine Zugriffsberechtigung. Der bisherige lange `cratebase://join/...`-Link wird ebenfalls verstanden.
4. Eigene Quellen anhaken, etwa `C:\Musik`, persönliche Collection und importierte DJ-Playlists. Über **Musikordner auswählen · sofort freigebbar** können weitere Unterordner hinzugefügt werden. Vorhandene Index-Einträge sind sofort nutzbar; neue Dateien werden unabhängig vom Assistenten im Hintergrund ergänzt.
5. **Verbindung testen**, danach **Verbinden und ausgewählte Quellen teilen**.

Dieser PC öffnet ausgehende Verbindungen zu Bakas Host. Die Rückanfragen für seine freigegebenen Dateien laufen über diesen Host zurück. Eine eigene öffentliche IP, zusätzliche Router-Portfreigabe oder manuelle TURN-/P2P-Konfiguration am zweiten PC wird für diesen Weg nicht benötigt. Beide Apps und der Host müssen online bleiben. Ein reiner Browser-Login verbindet keine zweite Desktop-Bibliothek.

## Wo die Musik erscheint

Im normalen linken Browserbaum erscheinen beispielsweise:

- **M:\Musik · Remote Baka** unter den Musikordnern bei MrsHetzer.
- **C:\Musik · Remote MrsHetzer** unter den Musikordnern bei Baka.
- **Traktor Collection · Remote Baka** beziehungsweise andere freigegebene Collections unter den Collections und Playlisten.

Unterordner und Playlist-Gruppen bleiben erhalten. Das Öffnen eines Musikordners oder Vorhören lädt nicht automatisch die gesamte Bibliothek herunter. Die bestehende Synchronisierung der gemeinsamen Collection arbeitet unabhängig davon mit den ausdrücklich gemeinsam ausgewählten Dateien.

Beim Taggen eines fremden Songs wird die einzelne Datei automatisch in den eigenen Collection-Ordner übernommen. Eigene Tags landen in der persönlichen Collection, getaggte Songs in der Shared Collection und mit Club markierte Songs zusätzlich in der Club Collection. Weitere Tags nutzen die vorhandene Kopie. Fehlt diese inzwischen, wird sie erneut geholt. Dafür muss die Quelle Kopieren erlauben; ohne dieses Recht wird keine erfolgreiche Übernahme vorgetäuscht. Der Assistent erstellt seine ausgewählten Quellen mit diesem Recht.

Die normalen Player-Tagbuttons können während eines Remote-Vorhörens den Remote-Song bearbeiten; eine blaue Kontextzeile benennt den Zieltrack. Fremde Markierungen bleiben blau, eigene grün. Remote-IDs werden nicht als lokale Track-IDs verwendet. Dadurch kann ein gleich nummerierter lokaler Track nicht versehentlich überschrieben werden.

## Teilnehmer und Anzeigenamen

Die Anzeige unterscheidet aktive Wiedergabe, lediglich verbunden, eigene Session und unbestätigten Status. Ein offener Netzwerkstream allein wird nicht als Beweis für aktives Mithören gewertet. Veraltete Heartbeats werden nach kurzer Zeit als unbestätigt angezeigt. Die App kann den Zustand ihrer Wiedergabe melden, nicht feststellen, ob physisch jemand Kopfhörer trägt.

## Entfernte Songs auf einem PC ohne eigene Musik hören

Ein Doppelklick in einer Remote-Quelle verwendet die aktuell gewählte Session.
Mit **Solo abspielen** wird der gemeinsame Raum verlassen und nur auf diesem PC
abgespielt. Titel, Wiedergabeuhr und RGB-Waveform erscheinen im normalen Player.
Der Empfänger benötigt weder den Laufwerksbuchstaben des Besitzers noch eine
vorherige lokale Collection-Kopie des Songs.

Für die Wiedergabe wird eine private komprimierte Audiokopie vorbereitet. Beim
ersten Laden kann daher je nach Verbindung und notwendiger Konvertierung etwas
Wartezeit entstehen; die App zeigt dies an. Der Cache ist auf etwa 1 GiB begrenzt,
erscheint nicht als Musikordner und erzeugt keine persönliche Collection oder
eigenen Tags. Auch reine Streaming-Freigaben werden unterstützt. Beim Taggen
wird weiterhin die gesondert berechtigte Übernahme des Originals verwendet.

Im Shared Listening startet der Client den Song beim zuständigen Raumbesitzer;
der lokale Desktop erhält auch ohne vorhandene Collection-Spiegeldatei eine
abspielbare Cache-Datei. Ein Wechsel zu Solo wird nicht durch verspätete
Hörraum-Abfragen wieder überschrieben. Fehler beim Laden werden sowohl in der
Remote-Liste als auch in der Hauptstatuszeile angezeigt. Host und Client sollten
denselben aktuellen Softwarestand verwenden.

Neue Steueraktionen verwenden den Anzeigenamen des Clients, nicht den Namen der Einladung. Die bisherige Einladung kann weiterhin anders heißen. Der Hinweis **letzte Steuerung** beschreibt die letzte Aktion und ist keine Behauptung, dass ausschließlich diese Person den Titel hört. Sichtbarkeitseinstellungen bleiben individuell.

Die Quellen-/Präsenzaktualisierung läuft unabhängig von der Audio-Uhr und von großen Bibliothekssynchronisierungen. Freigabewahl, Anzeigename und Rückkanal werden gespeichert. Beim normalen App-Neustart werden ausgewählte Session-Quellen wieder angeboten. Ausdrücklich beendete Session-Freigaben werden nicht vom Hintergrunddienst neu angelegt. Dauerhafte PC-Freigaben und Einladungen lassen sich weiterhin gezielt verwalten und widerrufen.

## Welche Links und Codes sind gemeint?

Der **PC-Freigabelink** aus diesem Assistenten verbindet zwei Bibliotheken mit den ausgewählten Quellen. Der **Code unter „Meine Audiogeräte verbinden“** verbindet hingegen einen eigenen Browser beziehungsweise ein eigenes Ausgabegerät zur Fernsteuerung; er ist keine Einladung für einen zweiten Nutzer-PC. Der **Handy-Server-Zugang** ist wiederum ein separater Zugang für die mobile App. Diese Zugänge erfüllen unterschiedliche Aufgaben.

## Übergänge auf dem verbundenen Desktop

Bei aktivem Automix kommen der vorbereitete Übergangsplan und die beiden
RGB-Waveforms vom zuständigen Raumbesitzer. Der Client ordnet dessen Track-IDs
seinen lokalen Wiedergabe- und Anzeige-IDs zu. Für die Anzeige von Spur B muss
der nächste Song noch nicht als lokale Originaldatei vorhanden sein.

Mixstart, Basswechsel und Fade-out werden damit auch auf dem zweiten Desktop
angezeigt. Zoomdaten, Vorhören und Markeränderungen werden über den bestehenden
authentifizierten Zugang zum Host weitergeleitet; der Host prüft weiterhin das
aktuelle Trackpaar und laufende Übergänge. Detaillierte Waveforms werden pro
Mixschlüssel zwischengespeichert, während kleine Statusabfragen weiterlaufen.
Der erste Abruf kann je nach Verbindung länger dauern. Solange der Host noch
keinen Plan vorbereitet hat oder Automix aus ist, gibt es keine fertige zweite
Übergangswaveform.

Falls der zusätzliche PCM-Decoder für Shared Listening fehlschlägt oder seine
native Wiedergabeuhr dauerhaft stehen bleibt, übernimmt automatisch der normale
Dateidecoder für dieselbe Session. Die App meldet diese Ersatzwiedergabe. Die
Raumsteuerung bleibt verbunden; dies ist keine Umschaltung auf eine eigene Solo-Session.

## Eigener Laptop und Heim-PC: persönliche Tags gemeinsam nutzen

Die normale PC-Verbindung teilt Musik, Playlist-Struktur und Bewertungen. Sie
erklärt zwei Geräte noch nicht zu derselben Person. Dafür gibt es **Eigene
Geräte · persönliche Tags synchronisieren** im PC-Assistenten sowie **Meine
eigenen PCs · Tags für Mini-Player / WoW koppeln** im Session-Menü.

1. Auf dem Heim-PC dort einen Gerätecode erzeugen. Er gilt fünf Minuten und
   kann einmal verwendet werden.
2. Auf dem Laptop denselben Dialog öffnen, den bereits verbundenen Heim-PC
   auswählen und dessen Code eingeben. Kein zusätzlicher Musik-Invite nötig.
3. Die eigenen Tag-Markierungen werden zusammengeführt. Zukünftige Änderungen
   laufen bei erreichbarem Profil-PC automatisch im Hintergrund; der Dialog
   zeigt den Stand und ausstehende Änderungen.

Das gilt auch für grüne Tags am laufenden Track im Mini-Player / WoW-Overlay.
Fremde Bibliotheksmarkierungen werden durch die Kopplung nicht zu eigenen Tags.
Gleichnamige Geräte wie DJBaka und DJBaka-KatLap bekommen einen Hinweis, werden
aber niemals allein anhand des Namens gekoppelt. Geräte-IDs bleiben verschieden.

Der Abgleich umfasst die booleschen Tags einschließlich der eigenen Felder und
deren Namen. Vorhandene persönliche Markierungen bleiben erhalten; entfernte
Tags werden ebenfalls übertragen. Widersprüchliche Änderungen desselben Felds
behalten den inzwischen geänderten Stand des Profil-PCs bei und werden im
Dialog gemeldet. Unverträgliche eigene Feldnamen müssen vor dem Koppeln
angeglichen werden. Rating, Genre und Kommentare werden hierdurch nicht zu
einem persönlichen Metadatenprofil erweitert.

Der Gerätecode erteilt einen eigenen, widerrufbaren Zugang ausschließlich für
diesen Tag-Abgleich. Er erweitert keine Musikfreigabe und erlaubt keine
Raumsteuerung. Profil-Abgleich allein lädt nicht die ganze Bibliothek herunter.
Angehörte/getaggte Remote-Dateien nutzen die bestehenden Wiedergabe- und
Collection-Wege. Der Profil-PC muss erreichbar sein; lokale Änderungen bleiben
bei Ausfall gespeichert und werden später nachgesendet.

Auf dem Profil-PC können einzelne Kopplungen widerrufen werden. Auf dem Laptop
kann die Verbindung getrennt werden; eigene Tags bleiben dabei bestehen.
Für die Funktion müssen beide Desktop-Apps aktualisiert sein.

## Collection-Dateispeicher je PC

Der PC-Assistent zeigt nun ausdrücklich den Collection-Dateispeicher dieses
PCs an und lässt ihn vor dem Verbinden auswählen. Standard ist der persönliche
Musikordner mit dem Unterordner **Cratebase**. Der Pfad wird nicht vom
Heim-PC auf den Laptop übertragen. Bestehende verwaltete Dateien können mit
ihren Datenbankzuordnungen umgezogen werden; ursprüngliche Musikordner bleiben
erhalten. Später lässt sich derselbe Speicher weiter unter Dateispeicher ändern.

Neue Dateien landen direkt unter `Genre/Artist/Artist - Titel.ext`. Collections
und Playlistbäume sind Zuordnungen in der Datenbank, keine zusätzlichen Kopien
pro Collection. Prüfsummen bleiben in der Datenbank; nur echte Namenskollisionen
bekommen einen numerischen Zusatz. Die Übertragung prüft Größe und SHA-256 und
erhält die Originalbytes einschließlich vorhandener eingebetteter Cover. Der
Dateikopf korrigiert bekannte falsche Audio-Endungen; beschädigte Originaldateien
werden dadurch nicht repariert. Windows-Dateisymbole hängen von den installierten
Dateizuordnungen ab.

Alte Standardablagen werden auf `Musik/Cratebase` umgestellt. Bestehende Dateien
werden erst nach einer Minute ohne Desktop-/Hörraumwiedergabe geordnet; beginnt
Musik, wird die Arbeit unterbrochen und später fortgesetzt. Die Schaltfläche
**Bestehende Collection-Dateien jetzt in diese Ablage einsortieren** führt die
Umstellung ausdrücklich aus. Track-IDs, Tags und Playlistzuordnungen bleiben
erhalten. Leere Altordner können bestehen bleiben.

## Wiederverbinden und Datenverbrauch

Der zuletzt gewählte gemeinsame Hörraum bleibt über Neustarts/Updates erhalten,
auch wenn der Host gerade offline ist. Die vorhandenen Verbindungsworker versuchen
weiter, ihn zu erreichen; ein neuer Einladungslink ist nicht nötig. Bewusst
gewähltes Solo bleibt Solo. Ein widerrufener oder abgelaufener Zugang muss erneut
freigegeben werden.

Auch die Wiedergabe aus einer temporären Session-Quelle behält ihre Quellidentität,
Queue-Einträge und Position. Flüchtige Session-Zugänge werden beim Neustart nicht
blind wiederverwendet: Die Quelle muss erneut gültig freigegeben und erreichbar
sein. Kommt ihr PC später online, bleibt die gespeicherte Wiedergabe bis dahin
erhalten und wird danach automatisch fortgesetzt. Die Vorbereitung läuft ohne
die gemeinsame Wiedergabesperre. Pause bleibt Pause; eine geleerte Warteschlange
bleibt leer. Bereits von einer älteren Version verlorene Wiedergabeinformationen
lassen sich nicht nachträglich aus einer leeren gespeicherten Session herstellen.

Unter **PCs verbinden → Datenverbrauch** lassen sich Upload und Download für
Hintergrunddaten getrennt speichern. Standard sind 64 KiB/s Upload und 128 KiB/s
Download, Minimum jeweils 16 KiB/s. Gleichzeitige Hintergrundübertragungen teilen
sich das jeweilige Budget. Originaldatei-Downloads werden am Sender standardmäßig
ebenfalls gedrosselt, auch bei älteren Clients. Laufende Audiostreams und explizites
Vorbereiten für die Wiedergabe nutzen den bevorzugten Weg zusätzlich: Die Einstellung
ist **kein Gesamtlimit des Netzwerkadapters**. Bei mehreren Hörern muss dafür
zusätzliche Uploadkapazität vorhanden sein.

Automatische Dateikopien können ausgeschaltet werden. Bereits laufende Dateien
können noch fertig werden. Die Dateikopie läuft unabhängig vom Abgleich von Tags,
Quellen und Wiedergabe; ein langsamer Download hält keine globale Dateisperre.
Pro Hintergrundrunde werden höchstens zwei neue Dateien übernommen. Vorhandene
Kopien werden wiederverwendet, auch während einer Ablageumstellung. Unveränderte
Reviews übertragen nur eine Versionsantwort; vollständige Hintergrundkataloge
werden ohne ausstehende Änderungen höchstens alle zehn Minuten neu geladen.
Eine ausdrücklich angeforderte Aktualisierung bleibt möglich.

## Prüfung der PC-Verbindung

Ein Doppelklick im Remote-Musikordner nutzt im Shared Listening den aktuell
ausgewählten Hörraum-Zugang. Alte Ordner-Einladungen oder zwischengespeicherte
Session-Quellen werden nicht als Steuerzugang verwendet. Eine zweite Einladung
ist dafür nicht nötig; der Ordner muss für diesen Raum freigegeben sein.
Ordnerfreigaben allein erhalten dadurch keine Hörraum-Steuerrechte.

Auch ein Start aus der persönlichen oder synchronisierten Collection auf dem
zweiten PC wird an den Host weitergegeben. Ist die ausgewählte lokale Quelle
für die Session freigegeben, bleiben Suche, Sortierung und Filter für die
Fortsetzung erhalten. Andernfalls kann eine importierte Kopie anhand ihrer
gespeicherten Quellidentität über die freigegebene Originalquelle gestartet
werden. Ein neuer eigener Song benötigt eine ausdrücklich freigegebene Quelle;
ein Klick auf Play veröffentlicht keine weiteren Ordner.

Der zweite PC lädt den bestätigten Folgetrack während der laufenden Wiedergabe
in seinen privaten Audiocache. Der Decoder plant nach dem gerenderten Mix die
Fortsetzung im eingehenden Original an dessen passender Quellposition voraus.
Eine geänderte angezeigte Mixdauer löst keinen erneuten Download derselben Datei
aus. Für dieses Vorladen müssen Host und Client den aktualisierten Stand nutzen.

`--pc-connection-checks` prüft zwei isolierte Desktop-Server mit Rückfreigaben ausschließlich über den Host: Ordnerzugriff in beide Richtungen, Playlist-Hierarchie, Audio größer als das normale JSON-Anfragelimit, Nutzerzuordnung, Präsenz, automatischen Download beim Taggen, Wiederfinden gelöschter Kopien sowie fehlende Kopierrechte und Widerruf. `--session-sources-checks`, `--collab-web-checks` und `--collaboration-sync-checks` prüfen die bestehenden Wege. `--recorder-checks` umfasst den Assistenten und die sichere Remote-Tag-Zuordnung in der Desktop-Oberfläche.
