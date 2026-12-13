# TelemetryPersistence – LB05

Der .NET-10-Dienst empfängt Wetter- und Gerätetelemetrie aus RabbitMQ und speichert Messpunkte für Wetter, PV, DC-Ladesäule, Batteriespeicher und Kühlhaus in InfluxDB. MQTT Explorer und Leitstand bleiben unabhängige Empfänger.

## Starten

Für den Live-Betrieb einmalig [Bucket und Tokens einrichten](../../docker/README.md#live-telemetrie-einrichten-lb05) und im Leitstand **Alles starten** wählen. Compose setzt `Influx:Live=true` ausschließlich für `Live-Sim-Data`, bindet das bucketbezogene Schreibtoken ein und erhält Checkpoints und Betriebslog in `docker/telemetry-state/`. Nach einem Schreibfehler beendet sich der Worker ohne MQTT-Quittierung; Docker startet ihn im Live-Betrieb erneut. Das ist keine Garantie für verlustfreie Aufzeichnung bei längeren Ausfällen.

### Isolierter Testbetrieb

Voraussetzungen: laufender RabbitMQ mit MQTT-Plugin, InfluxDB 2 mit **separatem Testbucket**, ein Schreibtoken für diesen Bucket, Master und [Wettersimulator mit MQTT](../WeatherSimulator/README.md). Erst Broker und InfluxDB starten, dann den Worker; für den ersten Wetterstrom anschließend Master und Wetter starten. Testbucket und Token vor dem Start in InfluxDB einrichten. Für den Worker aus dem Repository-Hauptordner in PowerShell 7:

```powershell
$env:ENERGYTWIN_INFLUX_TOKEN = Read-Host -MaskInput 'Schreibtoken für den Testbucket'
dotnet run --project src/TelemetryPersistence -- --Influx:Organization <organisation> --Influx:Bucket <testbucket>
Remove-Item Env:ENERGYTWIN_INFLUX_TOKEN
```

`<organisation>` und `<testbucket>` ersetzen. Der Worker beendet sich mit Strg+C. Das Token ausschließlich lokal in `ENERGYTWIN_INFLUX_TOKEN` übergeben, nicht als Argument oder in einer versionierten Datei.

| Konfiguration | Standard / Hinweis |
|---|---|
| `Mqtt:Host`, `Mqtt:Port` | `127.0.0.1`, `1883` |
| `Mqtt:ClientId` | `energytwin-lb05-weather-pilot`; je gleichzeitig laufendem Worker eindeutig |
| MQTT-Zugang | `ENERGYTWIN_MQTT_USER` und `ENERGYTWIN_MQTT_PASSWORD`, alternativ `Mqtt:EnvFile` (Standard: `docker/.env`, wenn das Repository gefunden wird) |
| `Influx:Url` | `http://127.0.0.1:8086` |
| `Influx:Organization`, `Influx:Bucket` | Pflichtangaben; der Bucket muss bestehen |
| `ENERGYTWIN_INFLUX_TOKEN` | Pflichtangabe in der Umgebung |

## Schnittstelle und Übergabe

- **Empfang:** Der `TelemetryWorker` registriert Quellen über `IMessageMapper` und abonniert im Pilot `energytwin/weather/+/measurements` mit MQTT 5 und QoS 1. Er verlangt ein bestätigtes QoS-1-Abo; eine feste Client-ID und eine Sitzungsablaufzeit von einer Stunde sind gesetzt. Wetterstatus werden nicht abonniert, leere Löschmeldungen und unveränderte Stände erzeugen keinen Punkt. Ungültige Nachrichten werden gemeldet und quittiert, damit sie den Empfang nicht blockieren.
- **Abbildung:** `WeatherMapper` schreibt das Measurement `weather` mit Tags `location`, `master_session` (GUID ohne Bindestriche) und `run_id`. Fields: `temperature_c` (°C, Float), `irradiation_w_m2` (W/m², Float), `condition`, `mode`, `model_hour_utc`, `message_id` (Text) und `seq` (Integer). Der Punktzeitstempel ist `simTimeUtc` in UTC, mit Schreibpräzision Nanosekunden und ohne Verschiebung. `model_hour_utc` bezeichnet den Wetter-Stundenbeginn. Abfragen nach dem simulierten Zeitraum wählen, nicht nach der Wanduhr.
- **Schreibadapter:** `ITelemetryWriter` erhält einen vorbereiteten `TelemetryPoint` und gibt `WriteResult` zurück. `InfluxHttpWriter` schreibt per HTTP Line Protocol und kennt weder Broker noch Wetter- oder PV-Felder. Dominik kann denselben Adapter um das endgültige Schema, weitere Feldtypen und produktive Wiederholungslogik erweitern; kein zweiter Schreibpfad nötig.
- **Fehlergrenze:** Ohne bestätigten Schreibzugriff keine MQTT-Quittierung; der Worker beendet sich mit Fehlercode, ohne eine lokale Warteschlange anzulegen. Die isolierte Probe belegt Wiederzustellung nach `HTTP 401` und manuellem Worker-Neustart mit derselben Client-ID. Im Live-Betrieb übernimmt Docker den Neustart. Downsampling bleibt offen.

## Gerätetelemetrie (LB05, Phase 3)

- **Empfang:** `DeviceMessageMapper` abonniert `energytwin/devices/+/measurements` und prüft den Umschlag nach dem [Nachrichtenvertrag](../../docs/contracts/Nachrichtenvertrag-LB03.md) §3. Weil das Topic den Gerätetyp nicht enthält, gibt es einen gemeinsamen Mapper; die Felder liefert je `deviceType` eine `IDeviceFieldMap`, registriert in `Program.cs`. Gerätetypen ohne Zuordnung werden quittiert, aber nicht gespeichert.
- **Qualitätsregeln:** Ein Punkt entsteht nur mit `masterSession`, `messageId`, `runId > 0` und Modellzeit. `noTime`, `masterLost`, `stale`, `standalone` und Altgeräte ohne Laufkennung ergeben keinen Punkt. Bei `invalidValue` fehlen die betroffenen Felder (Lücke, nie 0), `quality` und `quality_reason` stehen im Punkt. Ein unveränderter Stand und eine Änderung bei gleicher Modellzeit ergeben keinen zweiten Punkt. Diagnoseereignisse sind noch nicht umgesetzt.
- **Punkt:** Tags `device_id`, `master_session` (GUID ohne Bindestriche), `run_id`. Gemeinsame Fields `seq` (Integer), `message_id`, `quality`, `quality_reason` (Text). Zeitstempel ist `simTimeEpoch` (Modellzeit) in UTC.
- **DC-Ladesäule:** `ChargerFieldMap` schreibt das Measurement `charger` nach der [Feldliste](../../docs/contracts/Zeitreihenvertrag-LB05.md#feldliste-dc-ladesäule): Leistungen, Energie, Temperaturen und SOC als Float, Zustände, Codes und Fahrzeugzahlen als Integer. Der SOC eines Ladepunkts wird nur bei angestecktem Fahrzeug gespeichert. Schlüssel oder Einheit, die nicht zur Feldliste passen, weisen die Nachricht als ungültig zurück.
- **PV:** `PvFieldMap` schreibt das Measurement `pv` nach der [Feldliste](../../docs/contracts/Zeitreihenvertrag-LB05.md#messwertauswahl). `abschnittsenergie` ist ein kumulativer kWh-Zähler je Master-Lauf und PV-Prozess, kein Einzelintervall. Das zusätzliche Tag `pv_session` trennt Prozessabschnitte auch bei identischer Modellzeit. Ohne PV-Prozesskennung wird kein Punkt geschrieben. Änderungen bei gleicher Modellzeit landen separat in `pv_changes`.
- **Batteriespeicher:** `BatteryFieldMap` schreibt das Measurement `battery` nach der [Feldliste](../../docs/contracts/Zeitreihenvertrag-LB05.md#feldliste-batteriespeicher): Leistung, geladene und entladene Energie, SOC, Temperatur, Vollzyklen und Konfiguration als Float, Modus, Zustände und Fehlercode als Integer. `kumulierte_energie` ist der geladene Zähler; die entladene Energie steht getrennt in `entladene_energie`.
- **Kühlhaus:** `KuehlhausFieldMap` schreibt das Measurement `cold_room` nach der [Feldliste](../../docs/contracts/Zeitreihenvertrag-LB05.md#feldliste-kühlhaus). Der Gerätetyp im MQTT-Umschlag ist `IndustrialConsumer` (Registerwert 5), nicht `Kuehlhaus`. Leistung, Energie, Temperaturen und Laufzeit sind Floats, Tür, Kompressor, Zustände und Fehlercode Integer; die elektrische Leistung steht in `wirkleistung`, die thermische getrennt in `kaelteleistung`.
- **Weitere Geräte:** je eine Klasse mit `IDeviceFieldMap` und die Lesehilfen `DeviceFields.AddFloat`/`AddInteger` verwenden, dann in `Program.cs` registrieren.
- **Tests:** [`tests/TelemetryPersistence.Tests`](../../tests/TelemetryPersistence.Tests/README.md).

## Betriebslog für die Datenspeicherung

Der Worker protokolliert Schreibfehler und den ersten bestätigten Schreibzugriff danach. Aufeinanderfolgende gleichartige Fehler werden auch über einen Worker-Neustart hinweg in einem Eintrag mit Anzahl sowie erstem und letztem Zeitpunkt zusammengefasst. Das Log enthält höchstens 100 Einträge und keine Zugangsdaten, MQTT-Payloads oder erfolgreichen Einzelmessungen.

**Leitstand → Fehlerdiagnose → Datenspeicherung** liest im Live-Betrieb `docker/telemetry-state/telemetry-operations.json`, auch wenn InfluxDB nicht läuft. Für einen isolierten Probelauf Worker und Leitstand mit demselben absoluten Pfad über `Telemetry:OperationsLog` starten. Pro Datei schreibt genau ein Worker. Die Anzeige zeigt den letzten protokollierten Befund, keine laufende InfluxDB-Gesundheitsprüfung.

## Änderungsereignisse für PV und Wetter

`pv_changes` und `weather_changes` speichern beobachtete Feldänderungen bei exakt gleicher Modellzeit. Sie übernehmen die Lauf- und Quell-Tags des Messpunkts, bei PV auch `pv_session`. `event_id` als zusätzliches Tag hält mehrere Ereignisse zur selben Zeit getrennt. Es wird stabil aus Quellidentität und `message_id` abgeleitet. `changes` enthält ein JSON-Objekt mit `oldValue` und `newValue` je geändertem Feld; fehlende Werte und Qualitätsmetadaten gehören nicht zum fachlichen Vergleich. Ereignisse zählen nicht als Messpunkte und fließen nicht in die Energiebilanz ein.

Der Worker speichert je Quell- und Laufkennung den letzten beobachteten Stand samt bereits gesehenen Nachrichtenkennungen derselben Modellzeit. Das lokale Arbeitsverzeichnis ist über `Influx:CheckpointDirectory` konfigurierbar (Standard: `EnergyTwin/telemetry-checkpoints` unter den lokalen Anwendungsdaten). Es ist pro InfluxDB-Ziel und Worker-Client-ID getrennt und muss bei einem Worker-Neustart erhalten bleiben. Der Worker schreibt erst nach bestätigt erfolgreichem Datenbankzugriff den Checkpoint und quittiert danach MQTT. Wird ein Ereignis dazwischen erneut verarbeitet, schreibt dieselbe Ereigniskennung auf denselben InfluxDB-Punkt. Der Checkpoint ist keine Warteschlange; ohne den früher beobachteten Vergleichsstand lassen sich alte Änderungen nicht rückwirkend ableiten.

[Reproduzierbarer Wetter-Nachweis](../../docs/verification/lb05-weather-pilot/README.md) · [LB05-Vertrag](../../docs/contracts/Zeitreihenvertrag-LB05.md) · [Teamabstimmung](../../docs/planing/LB05-Teamabstimmung.md)
