# Übergangsberichte und Nachtests

Im Desktop-Player liegt **Übergang fehlgeschlagen** direkt unter **Öffentlich sichtbar**. Der Klick hält den tatsächlich gestarteten oder zuletzt abgeschlossenen Wechsel fest. Ein erst vorbereiteter zukünftiger Mix wird nicht als gehört erfasst. Der Dialog zeigt das eingefrorene A→B-Paar; spätere Trackwechsel ändern diesen Bericht nicht.

Wählbare Gründe: Offbeat, Phrasing/Vocals, Bass/Energie, fehlender Übergang/Pause, anderer Fehler sowie ein ausdrücklich guter Nachtest. Optional kann eine Beschreibung ergänzt werden. Ein erneuter Bericht über denselben Durchlauf aktualisiert die Bewertung.

Gespeichert werden lokal Trackidentität und Quellkontext, Mixmarker, Timing-Anker, vorhandene Sync-/Rendernachweise, Zeitpunkt, Serverposition und die beim Klick angezeigte Clientposition. Es gibt keinen Upload und keine Aufzeichnung des Mikrofons. Optional lassen sich kurze FLAC-Ausschnitte am Einstieg, Basswechsel und Ausstieg aus dem gerenderten Mix sichern. Ohne vorhandene Mixdatei bleiben Trackpaar und Messwerte erhalten; es wird keine Hörprobe erfunden. Generierte Hörproben sind insgesamt auf etwa 500 MB begrenzt, Berichte werden nicht automatisch gelöscht.

Die Daten liegen unter `%LOCALAPPDATA%\Cratebase\dj-learning\feedback` beziehungsweise im konfigurierten `CRATEBASE_DATA_DIR`. Die Hörproben zeigen das gerenderte Mixaudio, nicht eine Aufnahme des tatsächlich am Lautsprecher angekommenen Signals.

## Was daraus gelernt wird

Eine negative Bewertung verhindert die erneute automatische Freigabe der gleichen DJ-Mix-Rezeptur. Beide Songs bleiben verfügbar. Korrigiertes Timing, andere Tempoverarbeitung oder geänderte Quelldateien erhalten eine andere Rezepturidentität und müssen weiterhin die unabhängigen Audioprüfungen bestehen. Eine ausdrücklich gute Bewertung derselben Rezeptur kann deren Feedback-Sperre aufheben, aber keine fehlgeschlagene Sync-Prüfung übergehen.

Ein ausdrücklich guter und zuvor technisch bestätigter Mix wird außerdem in die vorhandene lokale Stilpräferenz übernommen. Ab drei passenden guten Beispielen kann die bevorzugte Übergangslänge das Ranking beeinflussen. Negative Bewertungen werden nicht zu positiven Beispielen. Das ist nachvollziehbare Feedback-Erinnerung, kein automatisches Nachtrainieren eines neuronalen Modells.

## Nachtest-Tracklisten

Im Set-Planer erstellt **Übergangs-Nachtests** Prüfpläne aus bis zu 20 zuletzt gemeldeten offenen Trackpaaren. **Bestätigte Nachtests einbeziehen** nimmt auf Wunsch auch früher fehlgeschlagene, später gut bewertete Paare dazu.

Jedes gemeldete A→B-Paar bleibt direkt hintereinander. Zwischen den Paaren werden anhand der eingestellten BPM-, Key- und Genre-Regeln direkte Verbindungen oder bis zu zwei Brückentracks gesucht. Nicht verbindbare Gruppen kommen in getrennte Sets. Diese Verbindungen sind Metadatenvorschläge, noch keine nachgewiesenen sauberen Audiomixe.

Die Pläne lassen sich speichern, mit **Phrasen analysieren** prüfen, vorhören und als Playlist speichern. Automatisches Umordnen ist für diese Prüfpläne gesperrt, damit die festen Fehlerpaare zusammenbleiben. Es gibt keine automatische Veröffentlichung oder Wiedergabe der Testsets in einer Shared Session.

## Popout: Autohover

Im Zahnrad-Menü aktiviert **Beim Darüberfahren ausklappen** den Autohover-Modus. Ohne Maus bleiben Songtitel und eine gegebenenfalls eingeschaltete Waveform sichtbar. Beim Darüberfahren öffnen sich die aktivierten Standard-Tags, eigenen Tags und Bedienelemente. Beim Verlassen folgt eine kurze Schonfrist; offene Untermenüs des Popouts halten es geöffnet. Die Einstellung bleibt nach Neustarts erhalten.
