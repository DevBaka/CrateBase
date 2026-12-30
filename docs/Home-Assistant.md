# Cratebase in Home Assistant

## Zwei Bausteine

- **Integration und Dashboard-Karte:** steuern einen laufenden Desktop oder Home Server. Aktueller Song, Play/Pause, vorheriger/nächster Titel, Lautstärke am Abspiel-PC, Tags, Playlist-Zuordnung, Suche und Musikbrowser.
- **Optionaler Home Server als lokale HA-App:** hält die zentrale Shared Collection und verbindet PCs über den Pi. Er benötigt keine Desktop-Oberfläche.

Die Integration allein speichert keine Musik. Sie kann auch einfach deinen vorhandenen Windows-PC steuern.

## Integration installieren

Das fertige Home-Assistant-ZIP enthält `custom_components`, `www` und `addons` direkt im Hauptverzeichnis.

1. `custom_components/cratebase` nach `/config/custom_components/cratebase` auf HA kopieren.
2. `www/cratebase-card.js` nach `/config/www/cratebase-card.js` kopieren.
3. HA neu starten. **Einstellungen → Geräte & Dienste → Integration hinzufügen → Cratebase**.
4. Serveradresse eingeben, etwa `http://192.168.1.20:5874`. Der API-Schlüssel steht in Cratebase unter **Handy-Server**. Kein PC-Einladungslink, OBS-Token oder Geräte-Pairingcode. Cratebase und dessen Server müssen laufen; für einen separaten HA-Rechner LAN-Zugriff aktivieren.
5. Unter Dashboard-Ressourcen `/local/cratebase-card.js` als **JavaScript-Modul** ergänzen. Nach einem Karten-Update die Ressourcen-Version erhöhen, z. B. `/local/cratebase-card.js?v=2`.
6. Manuelle Karte hinzufügen und den tatsächlichen Entity-Namen verwenden:

```yaml
type: custom:cratebase-card
entity: media_player.cratebase
volume_step: 5
show_tags: true
```

Die Karte zeigt eigene Tags grün und fremde Tags blau. Sie verwendet denselben Desktop-Steuerweg wie Stream Deck. Aktives Shared Listening und die automatische Originalübernahme beim Remote-Taggen bleiben damit erhalten. Die Track-ID schützt vor versehentlicher Markierung eines inzwischen gewechselten Songs.

Der Musikbrowser ist einklappbar und hat einen eigenen Scrollbereich. Ordner und Playlisten öffnen, Titel suchen und weitere Ergebnisse nachladen. Lokale Seiten enthalten höchstens 50 Songs; laufende Session-Freigaben anderer PCs sind ebenfalls zugänglich. Ein ausgeschalteter PC kann seine lokalen Dateien nicht weiter liefern. Die zentrale Shared Collection bleibt verfügbar, sobald die Dateien übertragen sind.

Unter **Aktuellen Song in Playlist aufnehmen** kannst du eine Ziel-Playlist wählen. Unter **PC-Freigabelink · Administrator** kann ein HA-Administrator den im Host-Assistenten angelegten privaten PC-Link abrufen. Am Home Server wird dieser beim ersten Start angelegt. Den Link auf anderen PCs unter **PCs verbinden → Anderer PC ist erreichbar** verwenden. Sichtbarkeitseinstellungen werden nicht durch die HA-Karte geändert.

## Einzelne Buttons und Automationen

Die Integration legt einen Media Player, separate Transport-Buttons und Tag-Switches an. Diese funktionieren auch auf Standard-HA-Karten ohne die eigene Cratebase-Karte.

```yaml
action: cratebase.tag
data:
  entity_id: media_player.cratebase
  tag: dark
```

```yaml
action: cratebase.volume_step
data:
  entity_id: media_player.cratebase
  step: -5
```

```yaml
action: cratebase.add_to_playlist
data:
  entity_id: media_player.cratebase
  playlist_id: 123
```

Die Karten-Auswahl zeigt Playlist-Namen und benötigt keine manuelle ID. Tags und benannte eigene Felder kommen aus Cratebase. Nach Umbenennen eigener Felder die Integration neu laden, um auch die Namen der einzelnen Switch-Entities zu erneuern.

HA-Benutzer benötigen Lese- beziehungsweise Steuerrechte für die ausgewählte Cratebase-Entity. Aktionen werden als Benutzer des angebundenen PCs/Servers ausgeführt. Verschiedene HA-Konten werden nicht automatisch unterschiedlichen Cratebase-Profilen zugeordnet. Zugangsdaten bleiben serverseitig in HA und werden nicht an die Dashboard-Karte geschickt.

## Pi als zentraler Host

Die vollständige Anleitung liegt im Paket unter `addons/cratebase/DOCS.md`. Die lokale HA-App enthält ihren passenden Quellstand unter `source`; nicht nur den Dockerfile-Ordner ohne diesen Unterordner kopieren.

Ein 64-Bit-HA-System auf Pi 4/5 beziehungsweise amd64 wird als Build-Ziel bereitgestellt. Dateien liegen beispielsweise unter `/share/cratebase/Collection`, Datenbank und Einstellungen unter `/data`. Eine externe Platte muss vorher von HA bereitgestellt und in diesem Share-Pfad sichtbar sein. Die App mountet oder formatiert keine Rohplatte. Ein neuer Host ersetzt auch nicht automatisch eine bestehende Router-Portweiterleitung auf deinen Windows-PC: externe PCs müssen die eingetragene Pi-Adresse tatsächlich erreichen können.

Die PCs verbinden sich über den Assistenten mit dem Pi, bieten ausgewählte Musikunterordner an und synchronisieren die getaggte Shared Collection. Eigene Tags bleiben in der persönlichen Collection des jeweiligen PCs; weitere Collections sind Datenbank-Zuordnungen und keine separaten Dateibäume. Den ersten Datentransfer abwarten, bevor ein Quell-PC ausgeschaltet wird.

Der Home Server hat keinen lokalen Audioausgang. Musik hört man über Desktop, Web oder Handy. Die HA-Karte am Pi kann den gemeinsamen Raum steuern; Lautstärke wird am jeweiligen Abspielgerät geregelt. Dafür kann eine zweite HA-Integration direkt den abspielenden Desktop anbinden. Rechenintensive Stem-/Automix-Arbeit auf einem Pi ist nicht als zuverlässig getestet zugesichert.

## Dateispeicher am Desktop

Unter **Dateispeicher** kann man den gemeinsamen Collection-Ordner wählen und später verschieben. Standard ist `Musik/Cratebase Collection`. Track-IDs, Tags, Cues und Playlist-Zuordnungen bleiben erhalten. Geprüfte Kopien werden zuerst angelegt, dann Datenbankpfade aktualisiert; alte Dateien werden erst nach erfolgreichem Abschluss entfernt. Abgebrochene Umzüge können erneut gestartet werden. Fehlende oder gesperrte Altdateien werden gemeldet statt ungefragt gelöscht.

Originale in deiner eigentlichen Musikbibliothek werden nicht pauschal umgezogen. Frühere USB-/Club-Exporte bleiben eigenständige Exporte und werden nicht automatisch gelöscht. Der bestehende USB-/Club-Export baut seine Dateistruktur weiter erst beim ausdrücklich gestarteten Export. Ein Pioneer-/rekordbox-Gerätedatenbankexport ist damit nicht neu implementiert.

## Prüfung und Grenzen

Geprüft sind Release-Builds, zwei lokale Server mit Host-Rückkanal, Remote-Ordnerzugriff, Shared-Room-Steuerung, ursprüngliche Dateiübernahme beim Taggen, Authentifizierung und veraltete Track-IDs. Ein echter Headless-Prozess prüft über den Python-HTTP-Adapter außerdem Suche, Pagination, Wiedergabe, Pause und eigene Tags. Desktop-Oberfläche und Stream-Deck-Zuordnung werden mit den vorhandenen Headless-UI-Tests geprüft. ARM64 wird als Linux-Buildziel veröffentlicht.

Auf diesem Arbeitsrechner sind weder Docker/WSL noch ein angeschlossener Home-Assistant-Pi vorhanden. Die HA-App und die Integration wurden deshalb nicht in deinem echten HA-System installiert oder im Pi-Dauerbetrieb getestet. Das Paket ist keine Behauptung über einen bereits eingerichteten Raspberry Pi.

Technische Schnittstellen: [HA Media Player](https://contributors.home-assistant.io/core/entities/media-player/), [HA App-Konfiguration](https://contributors.home-assistant.io/apps/reference/configuration/), [Microsoft .NET-Container](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/docker/building-net-docker-images?view=aspnetcore-10.0).
