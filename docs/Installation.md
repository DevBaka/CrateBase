# Cratebase unter Windows installieren

Das gesamte Cratebase-Windows-ZIP entpacken und `installer.bat` starten.
Auswahl: Desktop, Android per USB oder beides. Internet ist bei der Einrichtung
der privaten Medienlaufzeiten erforderlich. Windows x64 wird unterstützt.

Das verteilte Paket enthält eine eigenständig lauffähige .NET-Desktop-App und
eine fertige Android-APK. Endnutzer benötigen weder Python, .NET-SDK, Java noch
Android-SDK vorab. Die Microsoft-VC++-Laufzeit wird bei Bedarf über den signierten
Microsoft-Installer eingerichtet; Windows kann dafür Administratorzustimmung
oder einen Neustart verlangen. Python/FFmpeg bleiben privat unter
`%LOCALAPPDATA%\Cratebase`; globale Python-/PATH-Einstellungen werden nicht verändert.

Desktop: Installation standardmäßig unter `%LOCALAPPDATA%\Programs\Cratebase`,
Verknüpfungen auf Desktop und im Startmenü. Updates erhalten vorhandene
Collection-Daten unter `%LOCALAPPDATA%\Cratebase`. Programmversionen werden
getrennt abgelegt; keine vorhandenen Nutzerdaten werden gelöscht.

Android: USB-Debugging und gegebenenfalls „Installation über USB“ aktivieren,
Handy anschließen, entsperren und die USB-Abfragen bestätigen. Der Installer
richtet offizielle Android Platform Tools ein. Bei mehreren Geräten wird nach
dem Ziel gefragt. Fehlende herstellerspezifische USB-Treiber müssen gegebenenfalls
vom Gerätehersteller installiert werden. Es werden keine Gerätesperren umgangen.
Ein Update verwendet `adb install -r`; bei inkompatibler Signatur wird die
Installation abgebrochen, ohne die vorhandene App zu deinstallieren.

Optionale Aufrufe:

```
installer.bat -Mode Desktop -NoLaunch
installer.bat -Mode Both -Destination "D:\Apps\Cratebase"
installer.bat -Mode Android -DeviceSerial SERIAL
installer.bat -ValidateOnly
```

Entwickler: Android-APK bauen, dann `scripts\build-installer.ps1` ausführen.
`-ApkPath` erlaubt eine eigene signierte APK. Der aktuelle Prototyp verwendet
standardmäßig die Debug-APK; für öffentliche Releases einen verwalteten
Release-Signaturschlüssel verwenden, niemals im Repository speichern.
Das SHA-256-Manifest erkennt fehlende/beschädigte Paketdateien; es ersetzt keine
digitale Herausgebersignatur. Im Source-Checkout kann `installer.bat` ersatzweise
die vorhandene Bootstrap-Einrichtung nutzen; dabei wird ein privates .NET-SDK
zum Bauen heruntergeladen. Für Freunde das gebaute ZIP weitergeben.

## Starter und Installationspaket unterscheiden

`start.bat` im vollständigen Quellcode-Ordner ist ein Entwicklerstarter: Er lädt
fehlende private Laufzeiten und bei Bedarf ein .NET-SDK herunter und baut die App.
Die einzelne BAT-Datei allein reicht nicht. Für andere PCs das komplette gebaute
Windows-ZIP weitergeben und dort `installer.bat` benutzen. Es enthält die
.NET-Laufzeit bereits; Medienwerkzeuge werden beim ersten Einrichten nachgeladen.
Internet, Windows x64 und gegebenenfalls Administratorzustimmung für VC++ bleiben nötig.
Ein leerer privater Laufzeitordner ohne Python/.NET im Suchpfad wurde am 15.12.2026 getestet: Installation und Serverstart (HTTP 200) erfolgreich. Der installierte Apphost lief auch bei auf einen nicht vorhandenen Ordner gesetztem DOTNET_ROOT. Die VC++-Laufzeit war auf diesem Test-PC vorhanden. Ein kompletter Test in einer frisch installierten Windows-VM ist bisher nicht erfolgt.

## Gemeinsames Hören zwischen PCs

Einladung annehmen, unter **Collections & Collab → Gemeinsam hören** dem Raum
beitreten und dort **Eigenen Musikordner zur Session freigeben** wählen. Andere
Teilnehmer sehen die freigegebenen Quellen automatisch unter **Freunde & Musik**
und im Web. Persönliche Collection und ausdrücklich hinzugefügte Ordner sind
Session-Freigaben; nicht pauschal jede Festplatte. Beim Verlassen oder Zurückziehen
werden die Session-Freigaben widerrufen. Der jeweilige Besitzer-PC muss laufen.

Die App versucht LAN und verschlüsseltes Internet-P2P. Erreichbarkeit zwischen
beliebigen Routern ist nicht garantiert; bei blockiertem P2P sind TURN oder VPN
nötig. Drei isolierte Server-/Bibliotheksinstanzen werden im Integrationstest geprüft;
das ersetzt keinen Test auf mehreren physischen PCs in getrennten Netzen.

**Reviews & Feed** ist ein separates Community-Fenster. Unter **Erweitert** liegen
Verbindung, Offline-Konflikte und Protokoll; diese Bereiche sind standardmäßig zugeklappt.

## Updates über GitHub

In der Desktop-App **Updates → Nach Updates suchen** öffnen. Die App fragt das
neueste veröffentlichte stabile Release von `DevBaka/CrateBase` ab. Entwürfe,
Vorabversionen und GitHub-Quellcode-ZIPs werden nicht installiert. Windows-Pakete
heißen `Cratebase-Windows-JJJJMMTT-HHMMSS.zip`; der enthaltene Build-Stempel
ermöglicht den Vergleich mit der installierten Version.

**Update herunterladen** prüft Downloadgröße und die von GitHub gelieferte
SHA-256-Prüfsumme, entpackt das Paket und prüft dessen Build. Danach lässt sich
der Paketordner öffnen. Cratebase schließen und dort `installer.bat` starten;
denselben Installationsordner verwenden. Der direkte Installer-Start durch die
App ist in dieser Version noch nicht enthalten. Die Updateprüfung lädt keine
Zugangsschlüssel oder Bibliotheksdaten hoch; sie benötigt keine GitHub-Anmeldung.

Für eine neue Version als Entwickler:

1. Änderungen prüfen und `scripts\build-installer.ps1` ausführen.
2. Unter <https://github.com/DevBaka/CrateBase/releases> ein Release mit einem
   eindeutigen Versions-Tag erstellen, beispielsweise `v0.3.0`.
3. Das gerade gebaute Windows-ZIP aus `dist` unverändert als Release-Datei hochladen.
4. Release veröffentlichen und als neuestes stabiles Release markieren.

Im stabilen Kanal bietet ein Commit allein noch kein App-Update an. Neue öffentliche Releases
benötigen das fertige Paket als Anhang. Der Updater verwendet keinen eingebauten
privaten GitHub-Token. Ältere Installationen ohne Update-Button müssen einmal
manuell über das neue Paket aktualisiert werden. Android wird weiterhin über
den Installer/ADB aktualisiert; die Updateprüfung in der App betrifft Windows.

### Main / Entwicklungsstand

Im Updatefenster lässt sich **Main · Entwicklungsstand** wählen. Dieser Kanal
vergleicht den neuesten Commit auf `main` mit dem im installierten Paket gespeicherten
Commit. Auch ein neuer Commit ohne fertiges Paket wird angezeigt; dann bleibt der
Download deaktiviert. Lokale Builds mit nicht eingecheckten Änderungen behaupten
nicht, einem unveränderten Main-Commit zu entsprechen.

Der Workflow `.github/workflows/main-build.yml` baut bei jedem Push auf `main`
ein eigenständiges Windows-Paket, prüft Updater und Installer und legt es als
Vorabversion `main-<vollständiger Commit-SHA>` ab. Stabile Releases bleiben davon
getrennt. Es ist kein manuelles Release pro Commit nötig. Das Paket muss exakt
zu dem erkannten Commit passen; Download-Prüfsumme, Build und eingebetteter Commit
werden kontrolliert. Diese CI-Pakete enthalten nur Windows, keine neue Android-APK.

Der Workflow muss zuerst mit den Änderungen nach GitHub gepusht werden; GitHub
Actions und Schreibrechte des Workflow-Tokens für Releases müssen erlaubt sein.
Der Workflow wurde lokal vorbereitet und seine Build-/Testschritte lokal geprüft;
der erste tatsächliche GitHub-Lauf steht noch aus. Bestehende Clients brauchen
einmal ein Paket mit dem neuen Kanalwähler.

### Aktualisieren und automatisch neu starten

Im Updatefenster **Nach Updates suchen** und dann **Aktualisieren & neu starten**
wählen. Der Download wird anhand der GitHub-Prüfsumme, Paketversion und beim
Main-Kanal zusätzlich anhand des Commits geprüft. Anschließend werden alle
Desktop-Dateien anhand des Paketmanifests geprüft und die neue App samt Webserver
in einem separaten Programmordner getestet. Erst danach beendet Cratebase sich
normal, speichert den Wiedergabestand und die Einstellungen und startet die neue
Version am bisherigen Programmpfad. Verknüpfungen bleiben gültig. Wiedergabe und
Shared Listening werden während des Neustarts unterbrochen; Browser verbinden
sich anschließend wieder mit dem Server.

Laufende Aufnahmen und andere aktive Aufträge müssen zuerst beendet werden.
Der Updater erzwingt kein Beenden. Bei fehlenden Schreibrechten, gesperrten Dateien
oder einem fehlgeschlagenen Test bleibt die bisherige Installation erhalten.
Schlägt der Austausch oder der unmittelbare Neustart fehl, stellt der Updatehelfer
die vorherige Version wieder her und startet sie mit einer Fehlermeldung. Die alte
Programmversion bleibt als `.cratebase-backup-…` neben dem Programmordner liegen;
das ist eine Programmsicherung, keine Datenbank-Sicherung und kein automatisches
Rückgängigmachen späterer Datenbankänderungen.

Collection-Dateien und App-Daten außerhalb des Programmordners werden nicht
verschoben oder gelöscht. Zusätzliche portable Dateien werden übernommen,
einschließlich Einstellungen, die erst beim Schließen geschrieben werden.
Verknüpfte Programmordner/-dateien (Junctions/Symlinks) werden vorsichtshalber
abgelehnt. Updateberichte liegen unter `%LOCALAPPDATA%\Cratebase\updates\install-…`.
Es wird kein Systemdienst und kein Administratorrecht für beschreibbare
Benutzerinstallationen benötigt. Automatisches Installieren betrifft Windows;
Android und die optionale Home-Assistant-Serverinstallation bleiben separat.

Ältere App-Versionen, die bisher nur den Paketordner öffnen, benötigen einmalig
eine Installation dieses neuen Updaters. Ein nur lokal gebautes Paket wird nicht
automatisch auf GitHub veröffentlicht: dafür müssen die Änderungen nach `main`
gepusht oder als Release-Paket veröffentlicht werden.

### Eine erreichbare Domain als zentraler Vermittler

Ein Rechner mit eingehend erreichbarem HTTPS-Port kann den Cratebase-Relay
betreiben. Teilnehmer-PCs verbinden sich ausgehend zu diesem Relay; sie benötigen
keine eigene Router-Portfreigabe. Das funktioniert auch für Dateiübernahmen und
freigegebene Teilnehmerquellen, nicht nur für Steuerbefehle. Es ist ein eigener
HTTPS-Tunnel und kein TURN-Server.

Auf dem zentralen Rechner `start-collab-relay.bat` starten. Mit
`start-collab-relay.bat --add-device Name` je Teilnehmer getrennte Gerätezugänge
anlegen. Standardmäßig lauscht der Relay nur lokal auf Port 8785. Ein HTTPS-Reverse-
Proxy kann die Domain auf diesen lokalen Dienst führen; nach außen genügt dann
Port 443. Bei derselben Domain für Web und Relay müssen `/relay/v1/*` und `/share/*`
zum Relay gehen, die Weboberfläche zur Desktop-Webinstanz. Streaming/Long-Polling
darf der Proxy nicht puffern oder vorzeitig beenden.

Unter **Collections & Collab → Erweitert → Verbindung & Internet** aktivieren
Teilnehmer ihre ausgehende Relay-Verbindung und tragen Domain, Geräte-ID und
Geräteschlüssel ein. Die Freigabeadresse enthält zusätzlich die Gerätezuordnung;
der Einladungslink begrenzt die zugänglichen Quellen und Rechte. Domain allein
ersetzt diese Zugänge nicht. Ausgehend erlaubte Verbindungen allein machen den
zentralen Host ebenfalls noch nicht von außen erreichbar.

Der Host und die jeweils freigebenden PCs müssen laufen. Musik und Dateiübernahmen
belasten die Verbindung des zentralen Rechners. Es werden durch die App keine
Router- oder Firewall-Einstellungen automatisch verändert.
