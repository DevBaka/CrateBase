# Cratebase Home Server

Dieses lokale HA-App-Paket enthält den Quellstand im Unterordner `source`. Es wird als amd64/aarch64-Image gebaut; der Pi braucht ein 64-Bit-System. Der Server verwaltet Bibliothek, Shared Collection und HTTP-Rückkanal für verbundene PCs. Er ersetzt keinen angeschlossenen Desktop-Audioausgang.

1. Den vollständigen Ordner `cratebase` aus dem fertigen Paket nach `/addons/cratebase` kopieren. Lokale Apps/Add-ons im HA-Store neu laden und installieren.
2. In der Konfiguration einen eigenen API-Schlüssel mit mindestens 32 Zeichen festlegen. `public_address` muss die von den PCs erreichbare Adresse inklusive Port 5874 sein. Für LAN genügt die lokale Pi-Adresse; für externe PCs muss genau dieser Dienst erreichbar gemacht werden.
3. `storage_path` auf einen **Unterordner** des eingebundenen Speichers setzen, beispielsweise `/share/cratebase/Collection`. Die Platte muss von HA OS bereitgestellt und im Share-Verzeichnis sichtbar sein. Die App partitioniert, formatiert oder mountet keine Rohplatten. HA OS erlaubt keine beliebigen Windows-Pfade. Datenbank und Einstellungen liegen dauerhaft unter `/data`.
4. Optionale Musikunterordner unter `music_folders` angeben. Sie werden inkrementell im Hintergrund indexiert. Laufwerks-/Dateisystemwurzeln werden nicht freigegeben.
5. Die separate Cratebase-HA-Integration mit Pi-Adresse und demselben API-Schlüssel einrichten. In der Dashboard-Karte als Administrator **PC-Freigabelink** öffnen. Diesen Link auf den PCs unter **PCs verbinden → Anderer PC ist erreichbar** verwenden.

PCs bieten ihre ausdrücklich gewählten lokalen Quellen über ausgehende Verbindungen zum Pi an. Nur online erreichbare PCs können ihre eigenen Quelldateien liefern. Bereits getaggte und in die zentrale Shared Collection übernommene Dateien bleiben auf dem Serverspeicher verfügbar. Den ersten Datentransfer abwarten, bevor ein Quell-PC ausgeschaltet wird.

Ein Pi hat in dieser Version keinen lokalen Soundausgang über die App. Musik hört man über verbundene Desktop-/Web-/Handy-Clients. Lautstärke wird am jeweiligen Abspielgerät geregelt. Für rechenintensive Automix-/Stem-Analyse bleibt ein leistungsfähiger PC sinnvoll; eine Raspberry-Pi-Echtzeitgarantie gibt es nicht.

Vor dem Wechsel des Speichers Datenbank/HA-App sichern. Bei geändertem `storage_path` führt der Server den geprüften Collection-Umzug aus, bevor er Freigaben startet. Bestehende eigene Musikordner werden nicht pauschal verschoben.
