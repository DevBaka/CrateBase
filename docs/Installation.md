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

Ein Commit allein bietet noch kein App-Update an. Neue öffentliche Releases
benötigen das fertige Paket als Anhang. Der Updater verwendet keinen eingebauten
privaten GitHub-Token. Ältere Installationen ohne Update-Button müssen einmal
manuell über das neue Paket aktualisiert werden. Android wird weiterhin über
den Installer/ADB aktualisiert; die Updateprüfung in der App betrifft Windows.
