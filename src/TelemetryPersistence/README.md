# TelemetryPersistence – LB05-Wetterpilot

Eigenständig startbarer .NET-10-Dienst. Er empfängt Wettertelemetrie aus RabbitMQ und schreibt ausgewählte Messpunkte nach InfluxDB. MQTT Explorer und Leitstand bleiben unabhängige Empfänger. Der Pilot liest noch keine Gerätetelemetrie und verweigert Schreibzugriffe auf den vorgesehenen Produktivbucket `Live-Sim-Data`.

## Starten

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
- **Fehlergrenze des Piloten:** Ohne bestätigten Schreibzugriff keine MQTT-Quittierung für diesen Punkt; der Worker beendet sich mit Fehlercode, ohne eine lokale Warteschlange anzulegen. Der Nachweis zeigt Wiederzustellung nach einer Schreibablehnung (`HTTP 401`) und manuellem Worker-Neustart mit derselben Client-ID. Er belegt keine automatische Wiederholung und keinen Bestätigungsverlust nach erfolgreichem Schreiben. Beobachtete Änderungen bei exakt gleicher Zeit gehen noch nicht in einen separaten Ereignisstrom; der Pilot überschreibt dafür innerhalb seines beobachteten Stands keinen Punkt. Produktives Fehlerprotokoll, Downsampling, Geräte-Mapper und Web-Historie sind nicht Teil dieses Piloten.

[Reproduzierbarer Wetter-Nachweis](../../docs/verification/lb05-weather-pilot/README.md) · [LB05-Vertrag](../../docs/contracts/Zeitreihenvertrag-LB05.md) · [Teamabstimmung](../../docs/planing/LB05-Teamabstimmung.md)
