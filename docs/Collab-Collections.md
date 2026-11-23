# Collections & Collab

Stand: 14.11.2026. Desktop-Einstieg: **Collections & Collab** in der Library-Werkzeugleiste.

## Eigene Collections

»Collection anlegen« erzeugt eine zusätzliche Collection mit einer Playlist »Eingang«.
Sie erscheint links in der Library mit ◈ und kann wie eine normale Playlist-Gruppe
aufgeklappt werden. Darunter lassen sich weitere Gruppen/Playlisten anlegen. Tracks
werden als Referenzen einsortiert; ein Track kann in mehreren Collections liegen.
Die Club Collection samt ihrer Checkbox und dynamischen Auswahl bleibt bestehen.

## Gemeinsame Collection mit lokalen Kopien, z. B. Hetzers

Zwei getrennte Zugriffe sind vorgesehen:

- **Normale Library des anderen:** ansehen, streamen und gezielt kopieren; keine
  Schreibrechte auf dessen normale Library und kein automatischer Komplettdownload.
- **Gemeinsame Collection:** nur hier einsortierte Musik wird automatisch als
  Originaldatei auf beide PCs kopiert und offline bereitgestellt.

Beim Erstellen des Codes ist **Gemeinsame Collection: markierte Songs auf beide PCs
kopieren** standardmäßig aktiv. Eine solche Einladung baut beim Annehmen auch die
Gegenverbindung für die gemeinsame Collection auf. Zugriff auf andere Musik wird
separat und ausdrücklich ausgewählt; die gesamte normale Library wird nicht mehr
automatisch freigegeben. Die Verbindung kann direkt übers Internet, LAN oder VPN laufen.
Eine vorhandene, noch nicht anderweitig gekoppelte gleichnamige lokale Collection
wird beim Annehmen wiederverwendet, statt eine zweite „Hetzers“ anzulegen.

Jeder PC hat einen eigenen Zielordner, standardmäßig
`Musik\CollabCollections\Hetzers`. Vor der Einladung lässt er sich über
**Collection-Ordner ändern** einstellen, beim Annehmen unter **Optionale
Einstellungen / Collection-Ordner**. Änderungen an einem vorhandenen Zielpfad
verschieben oder löschen keine alten Dateien; bei Bedarf werden neue Kopien erstellt.

Die Collection erscheint als eigene Checkbox-Spalte und Schnellziel in der Library
und im Player unter Club.
Ein Klick auf **Hetzers** kopiert den ausgewählten bzw. aktuell laufenden Track in
den eigenen Collection-Ordner und sortiert ihn ein. Der Hintergrundabgleich prüft
alle 30 Sekunden; der andere PC übernimmt neue gemeinsame Tracks beim nächsten
erfolgreichen Abgleich, auch nach einer Offline-Phase. Die Collection-Buttons im
Freunde-Browser und Hörraum ermöglichen dasselbe für dort ausgewählte Remote-Tracks.
Beim Browsen/Hören allein werden keine Dateien kopiert.

Die Ordner verwenden dieselbe Genre-Zuordnung wie der Club-Export, beispielsweise
`Techno\Hard Techno\Artist - Titel [Dateikennung].flac`. Bekannte Anbieter-/Quellordner
werden nicht als zusätzliche Genre-Ebene übernommen; unbekannte Genre-Tags landen
zur Sichtung unter `00 Genre prüfen`. Inhaltsprüfsummen verhindern Hin-und-her-
Kopierschleifen und doppelte identische Dateien innerhalb derselben Collection.
Unvollständige oder fehlerhafte Transfers werden nicht als fertige Tracks registriert.
Probleme stehen am Peer-Status und im Änderungsprotokoll; andere Tracks können
weiter übernommen werden. Originaldateien außerhalb des Collection-Ordners bleiben
erhalten. Beide Zielordner bekommen eine eigene `Cratebase-Hetzers.nml`.

Der Dateiabgleich ist bewusst additiv: Ein Schnellbutton entfernt keine Dateien
oder fremden Playlist-Zuordnungen. Gemeinsame Playlisten lassen sich im
Freunde-Browser über die freigegebene Besitzerinstanz bearbeiten. Automatische
globale Löschungen und die konfliktfreie Verschmelzung unabhängig umbenannter
lokaler Playlist-Bäume sind kein Bestandteil dieses Dateiabgleichs. Bei mehreren
Freunden verteilt die einladende Besitzerinstanz die Beiträge weiter, sobald sie
wieder online ist; es gibt keinen zentralen VPS-Zwang.

## Banger und sichtbare Bewertungen anderer

**Banger** ist eine eigene dauerhafte Markierung, kein Ersatz für Sterne. Sie ist
in Tabellen, Filtern, Sortierung, Suche, Player und Collab-Reviews verfügbar.
Im Player steht Intro unter Extended, Banger über Trash und die zusätzlichen
Collection-Ziele unter Club.

Fremde veröffentlichte Trash-Markierungen bekommen einen roten, Banger-Markierungen
einen goldenen Rahmen bzw. Hintergrund. Der Tooltip nennt die Autoren. Das Häkchen
bleibt der eigene Wert. Auch beim Vorhören der ursprünglichen Datei können die
Bewertungen ihrer gemeinsamen Kopie angezeigt werden. Trash-/Banger-Schnellmarkierungen
an gemeinsam gekoppelten Tracks werden als Autorenbewertung übertragen; private
Review-Texte und Merklisten werden dadurch nicht mitveröffentlicht. Eine offline
gesetzte Markierung wird vorgemerkt und nach der Wiederverbindung übertragen.

Vor dem Öffnen der Verwaltung kann man Tracks in der Library auswählen und sie mit
»Library-Auswahl in Eingang übernehmen« der gewählten zusätzlichen Collection
zuordnen. Drag & Drop und Favoriten funktionieren mit deren regulären Playlisten.

## Schnellstart ohne Domain, VPN oder eigenen VPS

1. Auf beiden PCs die aktualisierte Cratebase-App einmal starten. Ein eigenes
   VPN, ein VPS, eine Domain und Zertifikate sind für die direkte Internet-Verbindung nicht nötig.
2. **Collections & Collab → Meine Collections & Einladungen** öffnen, Quelle und
   Rechte wählen und **Einladungscode erstellen** klicken.
3. Den vollständigen `cratebase://join/…`-Link privat an den Freund senden. Unter
   Windows öffnet er nach dem ersten App-Start Cratebase bzw. das Einladungsfenster
   der bereits laufenden App. Alternativ unter **Freunde · Browser & Streams**
   einfügen und **Einladung annehmen** klicken. Die Annahme bleibt ausdrücklich.
4. Cratebase vermittelt per PeerJS und WebRTC/ICE eine direkte Datenverbindung;
   vorhandene LAN-/VPN-Verbindungen sind ebenfalls nutzbar. Anzeigename ist optional. Neue
   Einladungen schützen sämtliche Collab-Nutzdaten Ende zu Ende; dafür ist auch bei
   HTTP als Transport keine zusätzliche Freigabe-Checkbox nötig.

Der Freigabedienst startet automatisch und wird bei weiteren App-Starts wieder
aktiviert. Er ist vom Android-/Owner-Server getrennt und nimmt ausschließlich
geschützte Collab-Anfragen an. Standardport ist intern 5876. Die Windows-Firewall
kann einmal um Netzwerkzugriff bitten. **Direkte Freigaben ausschalten** beendet
diesen Dienst, ohne den Android-Server abzuschalten. Ein neuer Einladungscode
aktiviert ihn wieder. Ein eventuell konfigurierter Relay wird separat deaktiviert.

Die Links enthalten die Peer-Kennung und geheime Freigabeschlüssel; sie sind kein
öffentlicher Benutzername. Über die stabile Peer-Kennung muss nach einer Änderung
der lokalen IP-Adresse nicht jedes Mal neu eingeladen werden.

Die öffentliche Vermittlung erfolgt über [PeerJS Cloud](https://peerjs.com/client/faq),
der native WebRTC-Datenkanal über [SIPSorcery](https://github.com/sipsorcery-org/sipsorcery).
Google und Cloudflare STUN unterstützen die Adressermittlung. Die Vermittler sehen
Netzwerk-/Signalisierungsdaten; Musik und Metadaten laufen verschlüsselt über den
Datenkanal und zusätzlich durch das geschützte Collab-Protokoll. Es gibt keine
öffentliche Suche nach Musikbibliotheken und keine zusätzliche externe Software.

**Standard ist Direkt-P2P ohne TURN-Relay**, entsprechend der gewählten Vorgabe.
In manchen Router-/Firewall-Konfigurationen gelingt keine direkte Verbindung.
Das Framework garantiert nicht die Erreichbarkeit durch jedes NAT. Unter **Verbindung**
lässt sich öffentliche Vermittlung ausschalten oder optional ein eigener/gehosteter
TURN-Zugang eintragen. Alte frei genutzte TURN-Adressen aus Beispielcode werden
nicht als funktionierende Standard-Relays ausgeliefert. Ohne TURN kann in schwierigen
Netzen ein VPN helfen. PeerJS Cloud und öffentliche STUN-Dienste haben hier keine
garantierte Verfügbarkeit; ein konfigurierter eigener HTTPS-Relay bleibt optional.

## Quellen und Rechte gezielt auswählen

Oben wird ausschließlich die gemeinsame Collection gewählt, z. B. **Hetzers**.
Die Cratebase Club Collection ist etwas anderes: die dynamische Auswahl aller
Club-tauglich markierten Tracks. Sie wird nicht versehentlich als gemeinsame
Collection vorausgewählt.

Unter **Zusätzlicher Zugriff für diesen Freund** gibt es getrennte Zeilen für:

- **Traktor Collection**, einschließlich importierter Hierarchie und Titel;
- **Cratebase Club Collection**, nur Club-tauglich markierte Tracks;
- eigene zusätzliche Collections;
- erfasste Musikordner und ausdrücklich gewählte Unterordner, z. B. `M:\Musik`
  oder `M:\Musik\Techno`.

Jede Zeile hat **Ansehen** durch Auswahl der Quelle sowie getrennte Optionen für
**Streamen** und **Kopieren**. Nicht ausgewählte Quellen bleiben gesperrt. Einzelne
Playlists werden nicht in dieser Auswahlliste aufgezählt; innerhalb der freigegebenen
Quelle können ihre Hierarchie bzw. Unterordner weiter gebrowst werden. Eine
Ordnerfreigabe schließt keine benachbarten Ordner ein. Es werden nur in Cratebase
erfasste Dateien angezeigt; einen neuen Musikordner zunächst in der Library einlesen.

Ein Link kann eine gemeinsame Collection und bis zu acht zusätzliche Zugriffe bündeln.
Der Empfänger gibt seine normale Library dadurch nicht automatisch zurück frei;
er erstellt dafür bei Bedarf einen eigenen Link mit eigener Quellenauswahl. Bestehende
Einladungen sind mit Quelle und Rechten benannt und können einzeln angepasst oder
widerrufen werden. Alte breite Freigaben bleiben bis zu ihrem Widerruf gültig.

## Erweiterte Einladungseinstellungen

1. Nur für manuell konfigurierte öffentliche Verbindungen den vorhandenen Server
   über »Handy-Server« starten. Eine direkte
   HTTPS-Adresse mit eigener Domain/Portfreigabe, ein VPN oder der unten beschriebene
   Relay sind möglich. Andere Ports als 443 sind erlaubt. Beim Relay genügt ein
   lokal erreichbarer Besitzer-Server; Teilnehmer brauchen keine Portfreigabe.
2. Unter »Meine Collections & Einladungen« gemeinsame Collection und/oder zusätzliche
   Quellen auswählen. Technische IDs und einzelne Playlists sind keine normale
   Quellenauswahl mehr. Ältere Vollcollection-Einladungen bleiben kompatibel.
3. Empfängerbezeichnung, Ablaufzeit und Rechte wählen: Metadaten lesen ist die
   Grundlage; **Streamen**, **Dateien übernehmen** und **Playlists gemeinsam
   bearbeiten** sowie **Gemeinsam hören / Raum steuern** lassen sich einzeln freigeben.
   Gemeinsames Hören benötigt auch Streaming-Recht.
4. Für eine reine Freigabe ohne gemeinsame Kopien den Schalter „Gemeinsame Collection“
   deaktivieren. Die Rechte an den Inhalten bestätigen und »Einladungscode erstellen« wählen.
   Den Einladungstext über einen eigenen Kanal an den gewünschten Freund senden.

Jede Einladung hat einen eigenen Schlüssel; der persönliche Handy-/Owner-Schlüssel
wird nicht weitergegeben. Einladungen lassen sich einzeln widerrufen. Widerruf und
Ablauf sperren neue Anfragen, löschen aber keine bereits übernommenen Dateien.

## Verbinden, browsen und streamen

Der Freund öffnet »Freunde · Browser & Streams«, vergibt einen Anzeigenamen und
fügt den Einladungscode ein. Ältere JSON-Einladungen bleiben lesbar. Der Browser zeigt ausschließlich den freigegebenen
Teilbaum. Tracks werden in Seiten zu 200 Einträgen mit Suche, BPM, Key, Genre,
Subgenre, Format, Bitrate und Club-/Extended-/Intro-/Trash-Markierungen angezeigt.
Gespeicherte Verbindungen werden im Hintergrund alle 30 Sekunden synchronisiert,
auch wenn der Dialog geschlossen ist. »Aktualisieren« ruft Änderungen sofort ab.
Der vollständige Metadaten-Katalog liegt pro Einladung in einer lokalen SQLite-
Datenbank. Nach der ersten erfolgreichen Synchronisierung sind Hierarchie, Suche
und Tracklisten auch ohne erreichbaren Besitzer verfügbar. Audiodateien werden
dabei nicht automatisch heruntergeladen. Unterbrochene Katalogübertragungen ersetzen
keinen vollständigen Stand. Die Besitzer-Datenbank liefert einen konsistenten
Snapshot, während lokale Playlist-Änderungen weiter möglich sind.

Die Stream-Vorschau verwendet 96/160/256/320 kbit/s MP3 und überträgt keine FLAC-
Originaldatei. Play/Pause und Stopp sind separat verfügbar; die Library-Wiedergabe
wird beim Vorhören pausiert. Der Stream ist eine Vorschau und hat noch keine
Waveform-/Seek-Integration in den Hauptplayer. Zugangsschlüssel stehen in HTTP-
Headern, nicht in Medien-URLs. HTTP ist standardmäßig verboten; eine bewusste
Ausnahme kann beim Erstellen und beim Annehmen der Einladung für vertraute
LAN-/VPN-Verbindungen gewählt werden.

## Übernehmen und gemeinsam bearbeiten

- **Gewählte Tracks lokal übernehmen:** lokale Zielplaylist und Datei-Zielordner
  wählen. Erst nach Größen-/SHA-256-Prüfung wird eine Originaldatei fertiggestellt
  und eingelesen. Namenskollisionen überschreiben keine vorhandene Datei.
- **Diesen Teilbaum als eigene Collection übernehmen:** Gruppen, Playlist-Reihenfolge
  und Tracks werden in eine neue lokale Collection übernommen. Nicht einsortierte
  Club-Tracks landen im Eingang. Die Dateien werden nur bei erlaubter Übernahme
  kopiert; Metadaten-/Streaming-Zugriff allein reicht dafür nicht.
- Erneute Übernahmen desselben Peer-Tracks verwenden den vorhandenen lokalen Track.
  Lokale Tags/Markierungen bleiben erhalten. Das ist eine Identität aus Host und
  Track-ID, keine automatische globale Dublettenanalyse aller vorhandenen Dateien.
- Mit Bearbeitungsrecht können Freunde gemeinsame Playlisten/Untergruppen anlegen,
  umbenennen, verschieben und löschen sowie bereits freigegebene Tracks zuordnen
  oder daraus entfernen. Die Freigabewurzel bleibt beim Besitzer. Neue eigene
  Musik stellt jeder über eine eigene Freigabe bereit; diese Version lädt keine
  lokalen Dateien automatisch auf den Computer des anderen hoch.
- Änderungen und Prüfungen des aktuellen Stands laufen in einer gemeinsamen
  SQLite-Schreibtransaktion. Veraltete Bearbeitungen werden abgewiesen, statt
  neuere Änderungen still zu überschreiben. Änderungen durch Kollegen erscheinen
  mit Empfängerbezeichnung im Protokoll. Original-Audiodateien werden beim Entfernen
  aus einer gemeinsamen Playlist nicht gelöscht.

Der Zielordner wird je Freigabe gespeichert und lässt sich im Freunde-Browser ändern.
Eine bewusste Teilbaum-Übernahme erstellt außerdem eine separate
`Cratebase-Collab-<ID>.nml` im Zielordner: nur die übernommene Collection, ihre
Playlist-Hierarchie und die realen lokalen Audiodateipfade. Genre, Kommentar und
Bewertung stammen aus der gewählten Tag-Ansicht. Cratebase-Markierungen bleiben in
der lokalen Datenbank; sie sind keine standardisierten Traktor-NML-Flags.

Abbruch einer Übernahme entfernt die aktuelle unvollständige `.part`-Datei. Bereits
fertig übernommene Tracks/Playlisten bleiben erhalten. Eine teilweise übernommene
Collection kann so geprüft und weiterverwendet werden. Die fertige Übernahme ist
eine eigene lokale Kopie; spätere Löschungen des Peers entfernen keine eigenen Dateien.

## Offline bearbeiten und Konflikte prüfen

Mit Bearbeitungsrecht werden Änderungen zunächst dauerhaft lokal vorgemerkt.
Neue Gruppen und Playlisten sind sofort benutzbar; auch ihre Track-Zuordnungen
werden bei der nächsten Verbindung übertragen. Im Reiter **Offline-Änderungen**
sind ausstehende, übernommene und widersprüchliche Aktionen sichtbar.

Bei parallelen Umbenennungen, Verschiebungen oder geänderten Löschzielen wird
die Aktion zur Prüfung angehalten. Sie kann verworfen oder nach Sichtung des
aktuellen Stands bewusst erneut vorgemerkt werden. Playlisten werden nicht allein
aufgrund eines neueren Zeitstempels überschrieben. Eine Operations-ID verhindert
doppelte Erstellung, falls die Antwort nach erfolgreichem Speichern verloren geht.
Eine widerrufene Einladung verhindert neue Serverzugriffe; bereits gespeicherte
Metadaten und übernommene Dateien werden dadurch nicht vom fremden PC gelöscht.

## Persönliche Tags, Reviews und Feed

Im Freunde-Browser bestimmt **Tags / Übernahme** die angezeigten und beim Einsortieren
übernommenen Werte: nur Besitzer, nur eigene Werte, beides oder ein ausgewählter
Teilnehmer. Bei **Beides** haben ausdrücklich gesetzte eigene Werte Vorrang, auch
`nein` und `0 Sterne`. Im Reiter **Reviews & Feed** stehen die Autorenwerte zusätzlich
getrennt nebeneinander. Autoren werden für den ausgewählten Track geladen; zuvor
geladene Reviews bleiben offline verfügbar. Ein Teilnehmer ohne veröffentlichte
Bewertung wird nicht durch die Besitzerbewertung ersetzt.

**Privat speichern** speichert persönliche Club-/Extended-/Intro-/Trash-Werte,
Genre/Subgenre, Kommentar, Sterne, Review und Merklisten lokal. Merklisten werden
mit `;` getrennt und lassen sich im Browser filtern, ohne die Musik herunterzuladen.
Unbestimmte Checkboxen bedeuten „kein eigener Wert“. Review ist ein separates
Meinungsfeld und überschreibt den Metadaten-Kommentar nicht. Bei schon importierten
Tracks werden gezielt geänderte Werte auch in der eigenen Library aktualisiert.
Änderungen aus der eigenen Library werden beim nächsten Lesen ebenfalls angezeigt.

Erst **Review & Bewertung veröffentlichen** gibt die eigene Bewertung für diese
Freigabe frei. Persönliche Merklisten werden dabei nicht veröffentlicht. Der Feed
zeigt freigegebene Reviews, Sterne und ausdrücklich geteilte Collection-Übernahmen
mit Autor, Track und Zeitpunkt. Collection-Aktivitäten brauchen die Checkbox
**Meine Collection-Übernahmen im Feed veröffentlichen**. Es gibt keine Überwachung
aller lokalen Library-Aktionen. Im geöffneten Feed werden Einträge alle 30 Sekunden
aktualisiert, zusätzlich gibt es einen Aktualisieren-Button.

Beim Übernehmen in eine lokale Playlist, Collection oder Club Collection gilt die
gewählte Tag-Ansicht; bei einer ausdrücklich erneuten Übernahme können dadurch auch
die Tags einer vorhandenen lokalen Kopie geändert werden. Die Club-Übernahme setzt
zusätzlich Club = ja. In gemeinsamen Playlisten bleiben Audiodateien Referenzen;
übernommene Tags werden dem eigenen Autor zugeordnet, statt globale Metadaten des
Besitzers zu überschreiben. Offline bleiben diese Tag-Kopien zunächst privat und
können später im Review-Reiter veröffentlicht werden.

## Gemeinsam hören

1. Eine Einladung mit Streaming- und Hörraum-Recht verwenden. Für den Besitzer
   selbst eine eigene Einladung erstellen und über die eigene lokale/VPN-Adresse
   verbinden. Alle Teilnehmer derselben Freigabewurzel teilen einen Hörraum.
2. Im Freunde-Browser einen Track wählen und im Raum starten oder unter
   **Gemeinsam hören** dem Raum beitreten. Andere Teilnehmer treten ebenfalls bei.
3. Tracks direkt starten oder zur Warteschlange hinzufügen. Alle berechtigten
   Teilnehmer können pausieren, fortsetzen, vor/zurück wechseln und die gemeinsame
   Position über den Regler samt Bestätigungsbutton ändern.
4. Eigene Lautstärke und **Nur für mich pausieren** ändern den Raum nicht.
   **Hörraum beitreten / folgen** nimmt die gemeinsame Wiedergabe wieder auf.
5. Aktuellen Track bewerten, persönliche Club-/Extended-/Intro-/Trash-Werte setzen
   oder mit Download-Recht gezielt lokal einsortieren.

Der Besitzer hält Warteschlange und Abspielposition; die Clients prüfen sie jede
Sekunde, berücksichtigen die Anfragelaufzeit und korrigieren größere Abweichungen
über authentifizierte Byte-Range-Anfragen. Das ist gemeinsames Vorhören, keine
samplegenaue Audio-Synchronisation zum gemeinsamen Live-Mixen. Streams werden im
Client nicht als permanente Musikdateien abgelegt. Der Besitzer erzeugt begrenzte
komprimierte Cache-Dateien wie beim normalen Streaming.

Gekoppelte gemeinsame Collections verwenden dieselbe Hörraum-Steuerung der
einladenden Instanz. Die unterschiedlichen lokalen Track-IDs werden über die
Dateikennung zugeordnet. Neue Beiträge müssen zunächst dorthin synchronisiert
sein, bevor sie im gemeinsamen Raum gewählt werden können.

Ein Hörraum verwendet die Musik der gewählten Freigabe, keine automatische Mischung
beliebiger Bibliotheken verschiedener Besitzer. Der Besitzer muss online bleiben.
Nach Besitzer-Neustart ist der Raum gestoppt; beim Verlassen stoppt nur die eigene
Wiedergabe. Gleichzeitige widersprüchliche Steuerbefehle werden nicht blind
überschrieben. Die Warteschlange ist auf 200 Einträge begrenzt.

## Internet ohne Portfreigabe an den Teilnehmer-PCs

Optional läuft ein eigener vertrauenswürdiger Relay auf einem öffentlich erreichbaren
Rechner/VPS. Alle Besitzer verbinden sich ausgehend mit ihm; Freunde verwenden die
Relay-Adresse aus der Einladung. Einladungen können zusätzlich einen zweiten
Verbindungsweg enthalten. Bei Verbindungsfehlern wird dieser für Lesezugriffe und
eindeutig identifizierte Offline-Aktionen verwendet.

1. Auf dem Relay-Rechner `start-collab-relay.bat --add-device Haupt-PC` ausführen.
   Geräte-ID und Geräteschlüssel sicher aufbewahren. Für weitere Besitzer wiederholen.
2. `start-collab-relay.bat` startet den Dienst. Seine Konfiguration liegt unter
   `%LOCALAPPDATA%\Cratebase\collab-relay\config.json`; alternativ `--config Pfad`.
3. Standard ist `127.0.0.1:8785`. Einen HTTPS-Reverse-Proxy davor betreiben oder
   `CertificatePath` auf eine PFX setzen, deren Passwort über
   `CRATEBASE_RELAY_CERT_PASSWORD` bereitgestellt wird. Für direkten externen Zugriff
   `AllowLan` aktivieren und den Relay-Rechner entsprechend erreichbar machen.
4. In Cratebase unter **Verbindung / Relay** öffentliche HTTPS-Adresse, Geräte-ID
   und Geräteschlüssel eintragen, aktivieren und verbinden. Status prüfen.
5. Einladungen erst danach erzeugen: Die Relay-Adresse wird mitgegeben. Freunde
   benötigen nur die Einladung, niemals den Geräteschlüssel.

Der Relay überträgt ausschließlich die Collab-API, nicht die Handy-Fernbedienung.
Einladungsrechte werden weiterhin beim Besitzer geprüft. **Neue Einladungen aus
der Oberfläche verwenden zusätzlich Ende-zu-Ende-Verschlüsselung**, unabhängig
von der äußeren HTTPS-Verbindung: AES-256-GCM mit getrennt authentifizierten,
geordneten Datenblöcken für Audio/Metadaten und authentifiziertem Übertragungsende.
Einladungsschlüssel werden nicht als Klartext-Bearer an den Relay geschickt.
Geschützte Einladungen akzeptieren keinen Rückfall auf die unverschlüsselte API.
Der Relay sieht Verbindungsadressen, eine pseudonyme Freigabe-ID, Größen und Timing,
aber keine entschlüsselten Inhalte. Er kann Verbindungen weiterhin blockieren.

**Ältere Einladungen bitte widerrufen und neu erstellen**; sie werden aus
Kompatibilitätsgründen nicht still auf ein anderes Protokoll umgestellt. Der
Einladungstext ist ein Zugangsschlüssel und nur über einen vertrauten Kanal zu
teilen. Das neue Protokoll hat kein externes Sicherheitsaudit und keine garantierte
Vorwärtsgeheimhaltung bei späterem Verlust eines Einladungsschlüssels. Bereits
berechtigte Zuhörer können Wiedergabe aufnehmen; dies ist kein Kopierschutz.

Ein VPS ist optional: Über ein vorhandenes VPN die VPN-Adresse des Besitzers
verwenden und den Relay deaktiviert lassen. Öffentlicher Relay-Betrieb soll weiterhin
HTTPS verwenden. HTTP ist eine ausdrücklich aktivierte Option für LAN/VPN; bei
neuen geschützten Einladungen bleiben die Collab-Nutzdaten zusätzlich verschlüsselt.

## Grenzen und noch ausstehende Praxistests

Dies sind direkte Verbindungen zwischen privaten Cratebase-Servern mit einer
verantwortlichen Besitzerinstanz je Freigabe. Es gibt keinen zentralen Musikdienst
und keine öffentliche Discovery. Der Relay muss selbst bereitgestellt werden;
ein öffentlicher Dienst ist nicht voreingestellt. Der Besitzer muss für neue
Audiodaten und die Annahme vorgemerkter Änderungen erreichbar sein. Offline-Browsen
und lokale Übernahmen funktionieren unabhängig davon. Der Stand wurde mit getrennten
lokalen Testbibliotheken einschließlich Relay und Wiederverbindung geprüft;
ein Test über mehrere echte Internetanschlüsse mit 3–10 Personen steht noch aus.

Eine spätere lokale LLM-Anreicherung mit Quellenlinks/Subgenres ist hier noch nicht
aktiviert. Freigaben lösen keine automatischen Online-Suchen nach Tracks aus.

## Rechtehinweis

Teile nur Musik, für die du die erforderlichen Rechte oder eine ausdrückliche
Erlaubnis hast. »Free Release«, »Bootleg« oder Mitgliedschaft in einem DJ-Pool
bedeuten nicht automatisch eine Weitergabe-Erlaubnis. Maßgeblich sind die konkrete
Lizenz/Erlaubnis, Vertragsbedingungen und das Recht des jeweiligen Landes.
Siehe [SoundClouds Erläuterung zu Free Downloads und Rechten](https://help.soundcloud.com/hc/en-us/articles/4402637382427-What-are-valid-and-invalid-reasons-for-filing-a-dispute)
und [Beatports Nutzungsbedingungen](https://support.beatport.com/hc/en-us/articles/4414997837716-Terms-and-Conditions).

## Prüfung

`dotnet run --project tests/Cratebase.IntegrationTests -c Release -- --collaboration-checks`
prüft zwei getrennte Bibliotheken, Freigabegrenzen, Rechte, Konflikte, Ablauf/
Widerruf, Übernahme, lokale Markierungen, Streaming und fehlerhafte/abgebrochene
Transfers. `--collaboration-audio-checks` ergänzt echtes stummgeschaltetes VLC-
Dekodieren des authentifizierten Streams. `--collaboration-ui-checks` prüft
Collection-Erzeugung und Referenzübernahme über die Oberfläche und rendert den Dialog.
`--collaboration-sync-checks` prüft zusätzlich Offline-Katalog, abhängige Offline-
Playlisten, Konfliktprüfung, idempotente Aktionen, gleichzeitige Besitzeränderungen,
Relay-Verbindung, Ausweichadresse und unveränderte Dateiübertragung.
Zusätzlich werden verschlüsselte Snapshots/Streams/Downloads, Klartext-Downgrade,
Replay und manipulierte Chiffretexte, mehrere Raumteilnehmer, Konflikte und
Positionswechsel, native VLC-Dekodierung und Seeking sowie private/veröffentlichte
Reviews, Feed und ausgewählte Tag-Übernahme einschließlich NML geprüft. Der UI-Test
bedient die Tag-Ansichten und private Review-Speicherung und rendert auch die neuen
Hörraum- und Review-Reiter.
`--collaboration-access-checks` prüft Musik-Unterordner samt Offline-Hierarchie,
Traktor-only-Filter auch innerhalb importierter Playlists, Club-Auswahl und getrennte
Zugriffsrechte einschließlich nachträglicher Änderung. `--collaboration-internet-checks`
nützt die echte öffentliche PeerJS-Vermittlung und prüft WebRTC-Katalog, Snapshot,
mehrere Datenfenster großer Dateiübertragungen, Streaming, Seeking und gegenseitige
Kopplung einer gemeinsamen Collection ohne HTTP-Adresse. Diese zwei Testinstanzen
laufen auf demselben PC; mehrere tatsächliche Internetanschlüsse sind noch separat
zu prüfen. Ein erzwungener TURN-Test ohne gültigen TURN-Zugang gilt nicht als bestanden.


## Webbrowser: Quellen und Hörraum

Im Browser bleiben Musikquelle und aktuelle Lobby getrennt. Unter „Aktuelle Lobby“
steht die gemeinsame Collection; im linken Browser können gleichzeitig freigegebene
Musikordner, Unterordner und Playlisten geöffnet werden. „+ Warteschlange“ übernimmt
in diese Lobby, „Im Raum spielen“ startet den Track für alle Teilnehmer. „Vorhören“
ist privat; „Hier mithören“ schaltet zurück zum gemeinsamen Raum.

Ein Track außerhalb der Lobby-Collection wird für den Hörraum vorübergehend
zum Streamen freigegeben. Das verändert weder Dateien noch Collection-Mitgliedschaft.
Die Quelle benötigt Streamingrechte; die Lobby benötigt Streaming- und Hörraumrechte.
Kopier- oder Playlist-Bearbeitungsrechte sind dafür nicht erforderlich. Ablauf oder
Widerruf der Quellfreigabe sperrt neue Streamanfragen. Original-Downloads bleiben
auf die ursprüngliche Freigabe beschränkt. Temporäre Raumfreigaben enden beim
Serverneustart. Bei gespiegelten Räumen auf einem anderen Besitzer müssen zusätzliche
Tracks derzeit auf dessen Server gestartet werden.

Die direkten Player-Tags Club, Extended, Intro, Banger und Trash gelten für den
gehörten Track, auch während ein anderer Ordner geöffnet ist. Persönliche Tags
bleiben der Einladung zugeordnet; Kommentare und Sterne bleiben beim Umschalten
eines Tags erhalten. Nur ausdrücklich freigegebene, in Cratebase erfasste
Musikordner sind sichtbar. Für weitere Quellen eine aktualisierte Einladung nutzen.

Prüfung: `node tests/collab-web-ui-checks.cjs` und Integrationstest
`--collab-web-checks` (zwei Teilnehmer, Ordnerübernahme, Rechte, Streaming und Widerruf).


Im Web-Hörraum legt „Automatisch weiter“ fest, ob nach der manuellen Warteschlange
aus der beim Start gewählten Quelle weitergespielt wird: „Der Reihe nach“ folgt
der Browser-Reihenfolge ab dem gestarteten Track; „Shuffle“ wählt noch nicht
gehörte Tracks derselben Quelle; „Aus“ beendet die Wiedergabe mit der Queue.
Suchtext und Quellordner werden beim expliziten Start gespeichert, nicht bei
späteren Browserwechseln. Fehlende Dateien werden übersprungen. Am Quellenende
wird gestoppt; es gibt keine automatische Endlosschleife. Die Steuerung gilt
für den ganzen Hörraum und benötigt dessen bestehendes Steuerungsrecht.


Die Web-Library verwendet getrennte Scrollbereiche für Quellenbrowser und Tabelle.
Player und Hörraum bleiben im unteren Bereich sichtbar. Die Warteschlange lässt
sich dort aufklappen, ohne den Quellenbrowser zu verschieben. Suche nach einem
bestimmten Metadatenfeld, Sortierung samt Richtung und kombinierbare Filterregeln
verwenden dieselben Felddefinitionen, Operatoren und Datenbankabfragen wie Desktop.
Filter werden vor der Paginierung angewandt. Die automatische Hörraum-Fortsetzung
behält auch Filter und Sortierung vom gestarteten Track bei.


## Experimenteller Web-Automix und Übergangseditor

Im Hörraum lässt sich Automix ausdrücklich zuschalten: kurzer Basswechsel,
sanfter längerer Basswechsel oder einfache Genre-Vorgabe (House/Techno sanft,
sonst kurz). Standard bleibt Aus. Der Server analysiert die Audioenergie und
Phrasen des aktuellen/nächsten Tracks und rendert den Übergang im eigenen
Cratebase-Cache. Beim Rendern kommen höchstens 0,5 Prozent Tempoanpassung,
180-Hz-Frequenztrennung, Bass-Crossfade und ein Limiter zum Einsatz. Ein neuer
Track wird hinter dem schon gehörten Mix-In fortgesetzt. Manuelle Queue-Einträge
haben weiterhin Vorrang vor automatisch gewählten Tracks.

„Übergang bearbeiten“ zeigt RGB-Waveforms für A/B, verschiebbare Start-,
Basswechsel-, Ende- und Einstiegsmarker, Zoom, Ausschnitt und private Vorschau.
Ziehen rastet auf geschätzten Beats ein; Shift erlaubt freie Positionierung.
Gültige Änderungen werden neu gerendert. Quellenwechsel oder zwischenzeitliche
Trackwechsel dürfen Marker nicht auf ein anderes Paar übertragen. Änderungen
am laufenden Übergang benötigen mindestens fünf Sekunden Vorlauf.

Bei fehlenden BPM, mehr als 0,5 Prozent BPM-Abstand, zu kurzen Tracks,
Renderfehlern oder verspäteter Vorbereitung bleibt die normale Wiedergabe aktiv.
Die Taktphase wird geschätzt; das ist keine sichere Vocalerkennung und keine
LLM-/Stem-gestützte Gesangsanalyse. Eine Vorschau und manuelle Kontrolle bleiben
nötig. Der Webclient kann auf den vorbereiteten Stream umschalten; vorhandene
native Clients besitzen diesen Streamwechsel noch nicht. Der Automix ist deshalb
zunächst eine experimentelle Web-Funktion, keine geprüfte Club-/Radiolösung.
Jingles, Sendeplanung, Ducking und ein zuverlässiger Vocal-/KI-Analyser folgen
als eigene Erweiterungen. Der Rendercache ist auf 1 GB begrenzt; bei vollem Cache
läuft normales Audio weiter. Es werden keine Dateien im Musik-/Traktor-Verzeichnis
angelegt oder verändert. Serverstop beendet Analyseaufträge und Hörraumzustände.


## Hauptbibliothek, Host-Player und Hör-Downloads

Zusätzliche Collections sind Playlist-Ordner in derselben Hauptdatenbank mit eigenen
Playlisten; Dateien werden dadurch nicht in eine isolierte zweite Datenbank verschoben.
Web-Markierungen bleiben zunächst persönlich. Der Besitzer kann je Einladung
„Tags in Hauptbibliothek übernehmen erlauben“ freigeben. Mit dem Web-Schalter
„Hauptbibliothek synchronisieren“ werden neue Tag-Änderungen gezielt in die
lokalen Trackdatensätze übernommen. Verifizierte, identische Collection-Kopien
werden ebenfalls aktualisiert; andere Metadaten bleiben erhalten. Bestehende
Bewertungen können im Einladungsdialog ausdrücklich nachträglich übernommen werden.
Die Desktop-Ansicht erhält eine Änderungsbenachrichtigung.

Unter Server/Weboberfläche erlaubt der Besitzer die Hörraum-Wiedergabe über den
Desktop-PC. Im Browser wählt „Wiedergabegerät → Host · Desktop-App“ den vorhandenen
Desktop-Player als Ausgabe; Browser-Audio bleibt dabei aus. Desktop-Transporttasten
steuern denselben Raum. Die Freigabe gilt für berechtigte Hörraum-Teilnehmer und ist
standardmäßig ausgeschaltet. Ein eigenes lokales Vorhören verlässt die Host-Ausgabe.

Für Link-Downloads müssen sowohl der Server als auch die Einladung das Recht
freigeben. Das Linkfeld neben der Warteschlange lädt über verwaltetes yt-dlp und
die offizielle Deno-Python-Distribution, ohne separate Installation durch den Nutzer.
Unterstützte Quellen sind zunächst HTTPS-Links von YouTube, SoundCloud und Bandcamp.
Anmeldung, Cookies, DRM-Umgehung, Liveübertragungen und komplette Playlist-Downloads
sind nicht vorgesehen. Limit: ein Auftrag, maximal 4 Stunden/1 GB Quelldatei.
Nur vollständig geladene MP3s werden eingelesen und in „Cratebase Downloads“ unter
der gemeinsamen Collection einsortiert und eingereiht. Unfertige Dateien liegen
vorübergehend in einem eigenen Unterordner. Standardziel ist Musik/Cratebase Downloads;
das Ziel lässt sich unter Server/Weboberfläche ändern. Nach Musikindexierung wird
der konfigurierte Musikordner als Vorgabe verwendet. Downloadberechtigung bedeutet
keine Aussage über die Rechte am jeweiligen Inhalt.

Browser-Sitzungen werden bis zu 90 Tage lokal verschlüsselt gespeichert. Unter
Windows sind die Schlüssel zusätzlich mit DPAPI an das Windows-Konto gebunden.
Serverneustarts verlangen keine erneute Einladungseingabe. Logout entfernt die
Sitzung; Ablauf und Widerruf der ursprünglichen Einladung werden weiterhin geprüft.
Bei bislang nur flüchtigen Sitzungen ist einmalige Neuanmeldung nach dem Update nötig.

„Musik indexieren“ liest einen ausgewählten Ordner samt Unterordnern in dieselbe
Datenbank ein. Vorhandene Wurzeln werden wiederverwendet, statt überlappende Pfade
neu anzulegen. Der Scan ist inkrementell und schreibt in Transaktionsbatches.
Neue Dateien werden dadurch auch ohne Traktor-Import suchbar. Im Web kann der
Suchbereich gezielt auf einen freigegebenen Musikordner gestellt werden. Ein erster
Scan von M:/Musik läuft mit einem Fortschrittsbericht unter LocalAppData/Cratebase/
music-index-progress.json; die Desktop-App zeigt diesen Status im Ordnerbereich.

Bestehende Einladungen werden im Standardbereich bearbeitet. Die Auswahl bleibt beim Speichern erhalten; Änderungen behalten denselben Schlüssel und gültigen Link. Neue Zugänge entstehen nur im getrennten, zunächst eingeklappten Bereich „Neue Einladung anlegen“.

## Hörraum-Player und Übernahme

Unter „Teilnehmer“ zeigt die Weboberfläche tatsächliche Wiedergabe, verbundene
pausierte Clients und verlorene Verbindungen (25 Sekunden ohne Heartbeat).
Anzeigenamen sind selbst gewählt; sie sind keine verifizierten Identitäten.
„In Desktop-App öffnen“ nutzt das vorhandene cratebase://-Protokoll. Fremde Clients
nehmen dieselbe Einladung an und folgen dem Raum; auf dem Host wird stattdessen
sein Hauptplayer verwendet, sofern die Desktop-Ausgabe in den Servereinstellungen
erlaubt ist. Das Collab-Fenster ist nicht modal. Im Kontextmenü der normalen
Tracktabelle kann der Host freigegebene Tracks einreihen oder sofort abspielen.
Nicht freigegebene Dateien werden dadurch nicht heimlich veröffentlicht.

Der ZIP-Export benötigt das Downloadrecht. Er enthält genre-sortierte Originale,
Collection.m3u8, einzelne Playlisten, Metadaten und eine Liste fehlender Dateien.
Pro Einladung ist alle zwölf Stunden ein neuer Snapshot möglich; derselbe fertige
Snapshot kann währenddessen erneut geladen werden. Export und Cooldown bleiben
über einen Neustart erhalten. Der Server braucht ausreichend freien Speicher.

Der Player zeigt eine separat gecachte RGB-Waveform. „Metadaten & Cues“ bearbeitet
bei vorhandenem Recht die Hauptbibliothek (Energie als Bewertung, Genre, Subgenre,
BPM, zwei Kommentare). Cues bleiben in Cratebase; Traktor-Dateien werden nicht
verändert. Eine Änderung nach zwischenzeitlichem Trackwechsel wird abgewiesen.

MP3s innerhalb des gewählten Bitratenprofils werden unverändert gestreamt, damit
keine zweite verlustbehaftete Kodierung erfolgt. Sonstige Formate werden weiterhin
ins gewählte Profil konvertiert. Downloads werden vor dem Einreihen für die
Standardqualität vorbereitet. Zeitabgleich verändert die Tonhöhe nicht mehr und
korrigiert gewöhnliche kleine Abweichungen nicht mit wiederholten Sprüngen.

Automix bleibt experimentell: Die fein aufgelöste Bass-Onset-Analyse ist von der
Anzeige-Waveform getrennt. Strukturwechsel richten den Basswechsel aus; passende
Einstiege des Folgetracks werden daran ausgerichtet. Kurze und sanfte Basswechsel
bleiben editierbar. Derzeit benötigt Automix bekannte BPM und höchstens 0,5 Prozent
Tempoabstand; bei größerem Abstand läuft die normale Wiedergabe. Es gibt noch
keinen verlässlichen Vocal-Detektor und keine Freigabe für unbeaufsichtigten
professionellen DJ-/Radiobetrieb.

Die Web-Waveform liegt jetzt anstelle des bisherigen Positionsreglers über der
Downloadzeile. Derselbe Bereich lässt sich mit Maus und Tastatur zum Springen
verwenden. Direkt darunter stehen Bewertung, Genre, Subgenre, Kommentar 1/2 und
BPM. Freigegebene Änderungen werden nach 650 ms Eingabepause oder beim Verlassen
des Feldes automatisch gespeichert; Status und Fehler stehen an den Feldern.
Ausstehende Änderungen behalten bei einem Trackwechsel ihre ursprüngliche
Track-ID und Quelle. Das Cue-Fenster speichert ausschließlich Cue-Änderungen.

### Übergangseditor und Vorbereitung (19.11.2026)

Der Web-Editor zeigt für beide Tracks eine Gesamtübersicht mit auswählbarem
Ausschnitt sowie eine vergrößerte Waveform. Das Raster verwendet die erkannten
Beatpositionen je Track; Shift beim Ziehen deaktiviert das Einrasten. Nach einer
Übergangsvorschau wird die vorherige lokale Raum- oder Privatwiedergabe wieder
aufgenommen. Änderungen an Stil oder Markern verwenden dieselben hochaufgelösten
Audioanalysen, solange die Quelldateien unverändert sind. Der 160-kbit/s-Stream wird
vor Veröffentlichung des fertigen Übergangs vorbereitet. Andere Qualitätsstufen
können beim ersten Abruf weiterhin eine zusätzliche Konvertierung benötigen.
Die bestehende Grenze von 0,5 Prozent Tempoabstand und die fehlende verlässliche
Vocalerkennung bleiben ausdrücklich bestehen.


## Quellen-Shuffle und dauerhafte Hörhistorie

Die Player-Tags enthalten zusätzlich die Reihe **Dark · Uplifting · Oldschool**.
Sie sind unabhängig voneinander, dauerhaft gespeichert und als Metadatenfilter
verfügbar. Für Shared Collection und persönliche Tag-Übernahme gelten dieselben
Rechte und Einstellungen wie bei den übrigen Markierungen.

„Quelle shufflen“ startet im ausgewählten Ordner/Unterordner bzw. der Playlist.
Wünsche/Ausschlüsse, Club-only und Trash überspringen gelten für diesen Durchlauf.
Die Vorbereitung läuft über alle passenden Datenbankseiten. Die manuelle
Warteschlange bleibt vorrangig; ein Shuffle-Durchlauf wiederholt keine Track-ID.

Das Warteschlangenlimit gilt für 200 noch ausstehende Anfragen, nicht für bereits
gehörte Titel. Automatische Fortsetzung lädt jeweils den nächsten passenden Track
nach. „Jetzt abspielen“ bleibt auch bei voller Warteschlange verfügbar; übrige
manuelle Anfragen bleiben erhalten. Die Anzeige zeigt den laufenden und kommende
Titel. Intern bleiben höchstens 20 vorherige Einträge für „Zurück“ verfügbar;
die vollständige Hörhistorie wird davon unabhängig gespeichert.

Direkt aufeinanderfolgende Kopien werden beim Weiterlaufen übersprungen: gleiche
Track-ID, gleicher bekannter Datei-Hash oder gleicher Interpret/Titel mit höchstens
zwei Sekunden Laufzeitabweichung. BPM und Key sind dafür unerheblich. Andere
Remix-/Edit-Bezeichnungen werden nicht zusammengefasst. Das ist eine vorsichtige
Wiedergabesperre, keine vollständige Audio-Duplikatsuche; ohne passende Metadaten
oder bekannten Hash können Kopien unerkannt bleiben. Dateien werden nicht gelöscht.

Im Desktop-Player schaltet der Button **Der Reihe nach / Zufällig** die eigene
Quellenwiedergabe oder – bei aktivem Raumplayer – den gemeinsamen Hörraum um.
Eine bereits aktive DJ-Automatik wird entsprechend angezeigt. Quelle, Suche und
Filter bleiben für die Fortsetzung erhalten.

„Hörhistorie“ zeigt tatsächliche Raum-Trackstarts, keine bloß vorgemerkten Titel.
Historien bleiben nach Neustart gespeichert. Mit Playlist-Bearbeitungsrecht kann
man eine Historie als Playlist in der Freigabe speichern. Tracks außerhalb der
aktuellen Freigabe werden dabei übersprungen und gezählt. Private Desktop-Historien
sind über diese Webfunktion nicht abrufbar. Für Traktor anschließend NML exportieren.


### Web-Automix: BPM-Spielraum und Übergabe

Die frühere Sperre ab 0,5 % BPM-Unterschied wurde auf maximal 6 % Tempoanpassung
geändert. Der eingehende Track wird während der Überblendung angepasst, danach
läuft er mit Originaltempo weiter. Dieser Tempowechsel kann hörbar sein; das ist
noch keine durchgehende Mastertempo-Engine. Ein dreisekündiger Abschnitt des
folgenden Tracks überbrückt die normale Raumabfrage bis zum Streamwechsel.
Der Player zeigt Vorbereitung, Bereitschaft und Fehler direkt an. Der gewählte
Automix-Stil bleibt pro Lobby gespeichert, die Wiedergabe selbst startet nach
Neustart weiterhin nicht automatisch. Fehlende BPM, zu große Tempoabstände oder
zu spät fertige Analysen führen weiterhin zur normalen Wiedergabe.
