# Cratebase für Elgato Stream Deck

## Installation

Windows und Stream Deck ab Version 7.1 werden unterstützt. Die erforderliche Node-Laufzeit kommt von Stream Deck; Endnutzer benötigen kein Node.js, Python oder .NET-SDK.

1. Cratebase aktualisieren und starten.
2. `com.cratebase.player.streamDeckPlugin` aus `dist` oder `Cratebase.streamDeckPlugin` aus dem Windows-Installationspaket doppelklicken.
3. In der Stream-Deck-Software unter **Cratebase** die gewünschten Aktionen auf Tasten ziehen.

Bestehende Profile und Tastenbelegungen werden von Cratebase nicht automatisch verändert. Ein Marketplace-Konto ist für dieses direkt ausgelieferte Plugin nicht erforderlich.

## Aktionen

- **Tag umschalten:** Tag auswählen, einschließlich eigener Felder und Untertypen für Love und Remix. Grün bedeutet eigener Tag, blau eine Markierung anderer Nutzer. Ein Tastendruck übernimmt eine blaue Markierung als eigene; ein weiterer entfernt die eigene. Die bestehenden persönlichen und Shared-Collection-Regeln bleiben aktiv.
- **Vorheriger Song**, **Nächster Song**, **Play / Pause:** dieselben Player-Aktionen wie in Cratebase, einschließlich Shared Listening.
- **Lautstärke ändern:** pro Taste Lauter oder Leiser und die Schrittgröße zwischen 0,1 und 100 Prozentpunkten konfigurieren. Standard: 5. Die Lautstärke bleibt zwischen 0 und 100.
- **Song in Playlist:** eine konkrete Playlist im Dropdown auswählen. Die Liste zeigt deren Ordnerpfad. **Tags und Playlisten aktualisieren** lädt neue oder umbenannte Ziele. Ein bereits enthaltener Song wird nicht noch einmal eingefügt.

Die Lautstärke betrifft den Cratebase-Desktop-Player, nicht die Windows-Systemlautstärke. Die Aktionen zielen auf den Song im Cratebase-Player. Separates Freigabe-Vorhören im Freunde-Browser wird nicht versehentlich als lokaler Player getaggt.

## Verbindung und Fehler

Das Plugin verbindet sich auf demselben Windows-PC über eine Named Pipe mit der Desktop-App. Die Pipe ist auf denselben Windows-Benutzer beschränkt. Es werden keine HTTP-Ports geöffnet, keine Server-Schlüssel kopiert und keine Zugangsdaten in Stream-Deck-Profilen hinterlegt.

Cratebase muss laufen. Ohne Verbindung steht **Offline** auf den Tasten. Aktionen werden nicht heimlich für einen späteren Start aufgehoben. Tag- und Playlist-Befehle enthalten die beim Tastendruck bekannte Track-ID; ist der Song inzwischen gewechselt, wird die Aktion abgelehnt. Erneut drücken, wenn die Taste den aktuellen Zustand zeigt.

Die Verbindung gehört zur zuerst gestarteten Cratebase-Instanz des Benutzers. Für die Bedienung nur eine Instanz gleichzeitig verwenden.

## Autohover im Popout

Unter **⚙ → Beim Darüberfahren ausklappen** gibt es drei unabhängig gespeicherte Werte:

- **Einblendzeit:** 0–3000 ms.
- **Ausblendzeit:** 0–3000 ms.
- **Wartezeit vor dem Einklappen:** 0–10000 ms.

0 ms deaktiviert den jeweiligen Fade beziehungsweise die Wartezeit. Nur die zusätzlichen Bereiche werden ausgeblendet; Songtitel und die aktivierte Waveform bleiben sichtbar. Ein Richtungswechsel setzt den Fade am aktuellen Deckkraftwert fort. Offene Tag-Untermenüs des Popouts halten es geöffnet.

## Entwicklung und Prüfung

`scripts/build-streamdeck.ps1 -NodeDirectory <Node-24-Ordner>` installiert die im Lockfile festgelegten Buildwerkzeuge, erzeugt die eigenen Icons, führt Plugin-Tests und die offizielle Elgato-Manifestprüfung aus und baut das `.streamDeckPlugin` mit Elgatos CLI. `scripts/build-installer.ps1` legt ein vorhandenes Plugin-Paket zusätzlich an die Wurzel des Windows-ZIPs.

App-/Integrationstests: `--streamdeck-checks` für die lokale IPC-Verbindung und `--recorder-checks` für Player-Aktionen, Playlist-Ziele, Tags sowie Autohover-Fades. Plugin-Protokolltests liegen unter `streamdeck/tests`.

SDK-Quellen: [Manifest](https://docs.elgato.com/streamdeck/sdk/references/manifest/), [WebSocket-Registrierung und Aktionen](https://docs.elgato.com/streamdeck/sdk/references/websocket/plugin/), [Einstellungsoberfläche](https://docs.elgato.com/streamdeck/sdk/references/websocket/ui/), [Paketverteilung](https://docs.elgato.com/streamdeck/sdk/introduction/distribution/).
