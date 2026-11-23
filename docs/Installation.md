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
