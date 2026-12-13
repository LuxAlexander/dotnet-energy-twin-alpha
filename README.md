# EnergyTwin – verteiltes Energiesystem (LB02/LB03, Team Alpha)

Simulation eines Energiesystems aus mehreren getrennten Programmen: ein Simulations-Master gibt die virtuelle Zeit vor,
ein Wettersimulator liefert deterministisches Wetter, vier Feldgeräte (PV, Batterie, DC-Ladesäule, Kühlhaus) simulieren
Anlagen, ein Modbus-Diagnose-Client liest und schreibt Register. In LB03 veröffentlicht ein Gateway die Gerätedaten
über MQTT an RabbitMQ; der Wetterdienst kann zusätzlich Wetterdaten veröffentlichen. Alles läuft lokal, ohne Internet zur Laufzeit.

## Zuständigkeiten

| Baustein | Verantwortlich | Dokumentation |
|---|---|---|
| Simulations-Master, `SimCore.Time`, `SimCore.TimeSync`; Zeit-/Sync-Verträge in `SimCore.Contracts` | Susanne Lastowicka | [`src/SimulationMaster/README.md`](src/SimulationMaster/README.md), [`src/SimCore.Time/README.md`](src/SimCore.Time/README.md), [`src/SimCore.TimeSync/README.md`](src/SimCore.TimeSync/README.md) |
| Wettersimulator, Wetterverträge in `SimCore.Contracts`, PV-Anlage, gemeinsame Bausteine (`Shared`, `Shared.Config`) | Alexander Lux | [`src/WeatherSimulator/README.md`](src/WeatherSimulator/README.md), [`src/Devices/PvSimulator/README.md`](src/Devices/PvSimulator/README.md), [`src/Shared/README.md`](src/Shared/README.md) |
| Batteriespeicher | Dominik Zach | [`src/Devices/BatterySimulator/README.md`](src/Devices/BatterySimulator/README.md) |
| DC-Ladesäule (2 Ladepunkte), Modbus-Diagnose-Client, `Modbus.Contracts`, `Devices.Common` | Susanne Lastowicka | [`src/Devices/DualPortCharger/README.md`](src/Devices/DualPortCharger/README.md), [`src/ModbusDiagnosticClient/README.md`](src/ModbusDiagnosticClient/README.md), [`src/Modbus.Contracts/README.md`](src/Modbus.Contracts/README.md), [`src/Devices.Common/README.md`](src/Devices.Common/README.md) |
| Industrieverbraucher (Kühlhaus, viertes Feldgerät) | Dominik Zach (LB01-Modell und LB02-Umbau) | [`src/Devices/KuehlhausSimulator/README.md`](src/Devices/KuehlhausSimulator/README.md) |

### Aufgabe 03 – Modbus zu RabbitMQ (neue Module)

Entschieden: Übertragung per **MQTT** (RabbitMQ-MQTT-Plugin, Port 1883); als Viewer dient ein MQTT-Werkzeug
**MQTT Explorer 0.3.5 portable**, eingerichtet und lokal geprüft; ein eigener Viewer ist damit nicht nötig.
Leere Zuständigkeitsfelder bleiben unzugeteilt.

| Baustein | Verantwortlich | Dokumentation |
|---|---|---|
| Modbus–RabbitMQ-Gateway, `Modbus.Client` | Susanne Lastowicka | [`src/ModbusRabbitGateway/README.md`](src/ModbusRabbitGateway/README.md), [`src/Modbus.Client/README.md`](src/Modbus.Client/README.md) |
| Nachrichtenvertrag (Format, Topics, Qualitätsstatus, Beispielnachricht) | Susanne Lastowicka | [`docs/Nachrichtenvertrag-LB03.md`](docs/Nachrichtenvertrag-LB03.md) (Entwurf) |
| Wetter zusätzlich über MQTT, Klimaprofile Sahara/Antarktis | Alexander Lux | [`Wettervertrag`](docs/Wetter-Nachrichtenvertrag-LB03.md), [`Nachweis`](docs/nachweise/2026-11-08-wetter-mqtt/README.md) |
| Messwerte im Vertrag: DC-Ladesäule | Susanne Lastowicka | |
| Messwerte im Vertrag: PV-Anlage | | |
| Messwerte im Vertrag: Batteriespeicher | | |
| Messwerte im Vertrag: Kühlhaus | | |
| SRS `docs/SRS-LB03.md` | | [`docs/SRS-LB03.md`](docs/SRS-LB03.md) (Entwurf mit Gateway-Teil) |
| RabbitMQ unter Docker (Compose, `.env.example`, Start/Status/Stopp) | Alexander Lux | [`docker/README.md`](docker/README.md), lokaler Lauf mit allen vier Geräten geprüft |
| PV-Simulator als Docker-Container (LB04) | Alexander Lux | [PV-Dockerfile](docker/PvSimulator.Dockerfile), [Build und Betrieb](docker/README.md#pv-simulator-im-container-lb04), [Probelauf](docs/nachweise/2026-11-15-pv-container/README.md) |
| Kühlhaus-Simulator als Docker-Container (LB04) | Dominik Zach | [Kühlhaus-Dockerfile](docker/KuehlhausSimulator.Dockerfile), [Build und Betrieb](docker/README.md#kuehlhaus-simulator-im-container-lb04); kein Nachweis vorhanden |
| Ladesäulen-Simulator als Docker-Container (LB04) | Susanne Lastowicka | [Ladesäulen-Dockerfile](docker/DualPortCharger.Dockerfile), [Build und Betrieb](docker/README.md#ladesaeulen-simulator-im-container-lb04); kein Nachweis vorhanden |
| Viewer: MQTT Explorer portable, JSON und Live-Verläufe | Alexander Lux | [Anleitung](docs/viewer/README.md), [textueller Nachweis](docs/nachweise/2026-11-08-viewer/README.md) |
| Funktionsnachweise 1–7 | | [`docs/nachweise/`](docs/nachweise/2026-11-08-gateway-mit-master/README.md) (Lauf mit Ladesäule und Master) |
| Optional: zusätzliche TimeSim-Nachrichten über RabbitMQ | | Wetter-MQTT ist separat oben dokumentiert; Zeitsteuerung bleibt TCP |
| Eigener Skill `readTask` | Susanne Lastowicka | [`skills/readTask/README.md`](skills/readTask/README.md) |
| Eigener Skill „Let's Document“ | Alexander Lux | [`skills/lets-document/README.md`](skills/lets-document/README.md), [Anwendungsnachweis](docs/nachweise/2026-11-08-lets-document/README.md) |
| Eigener Skill `probelauf` | Dominik Zach | [`skills/probelauf/README.md`](skills/probelauf/README.md), [Anwendungsnachweis](docs/nachweise/2026-11-08-probelauf-skill/README.md) |
| Eigener Skill `doku-sync` | Dominik Zach | [`skills/doku-sync/README.md`](skills/doku-sync/README.md) |

## LB05: Telemetrie als Zeitreihe

[`TelemetryPersistence`](src/TelemetryPersistence/README.md) liest Wetter- und Gerätetelemetrie aus RabbitMQ und schreibt sie nach InfluxDB. Nach der [einmaligen Einrichtung](docker/README.md#live-telemetrie-einrichten-lb05) startet der Leitstand den Dienst unter **Alles starten** automatisch für `Live-Sim-Data`.
Der [Wetter-Probelauf](docs/verification/lb05-weather-pilot/README.md) belegt den optionalen Weg Wetter → RabbitMQ → InfluxDB.
Der Leitstand bietet [PV-Historie mit NDJSON-Export](src/EnergyTwin.Web/README.md#pv-historie-und-export-lb05-pilot) und [Wetterexport](src/EnergyTwin.Web/README.md#wetterexport-lb05-pilot) je Simulationslauf aus dem Live-Bucket. Die Downloads enthalten Messpunkte und separat gespeicherte Änderungsereignisse.
Der [Ladesäulen-Nachweis](docs/verification/lb05-charger/README.md) belegt den Pflichtweg Modbus → Gateway → RabbitMQ → InfluxDB
für die DC-Ladesäule, einschließlich Datenbank-Neustart und ungültiger Nachricht. Der [gemeinsame Probelauf](docs/verification/lb05-weather-pilot/README.md#gemeinsamer-geräte--und-api-probelauf) prüft alle vier Feldgeräte bis zum InfluxDB-Testbucket und zur JSON-API.
Vertrag und Schema: [Zeitreihenvertrag](docs/contracts/Zeitreihenvertrag-LB05.md); Stand der Arbeiten: [Umsetzungsplan](docs/planing/LB05-Umsetzungsplan.md).

| Beitrag LB05 | Verantwortlich | Stand | Dokumentation |
|---|---|---|---|
| Worker-Gerüst, InfluxDB-Schreibadapter, Wetter-Zuordnung | Alexander Lux | umgesetzt | [TelemetryPersistence](src/TelemetryPersistence/README.md), [Wetter-Nachweis](docs/verification/lb05-weather-pilot/README.md) |
| PV-Laufenergie, PV-Zuordnung am gemeinsamen Gerätepfad | Alexander Lux | im Testbucket umgesetzt | [PV-Nachweis](docs/verification/lb05-weather-pilot/README.md#pv-über-modbus-gateway-und-rabbitmq) |
| Laufkennung in Modbus 50–59, Gateway-Felder `masterSession`/`messageId`, gemeinsamer Geräte-Mapper, Feldliste und Zuordnung der DC-Ladesäule | Susanne Lastowicka | umgesetzt und nachgewiesen | [Modbus.Contracts](src/Modbus.Contracts/README.md#laufkennung-holding-registers-5059-lb05), [Nachrichtenvertrag](docs/contracts/Nachrichtenvertrag-LB03.md), [Feldliste und Schema](docs/contracts/Zeitreihenvertrag-LB05.md#feldliste-dc-ladesäule), [Ladesäulen-Nachweis](docs/verification/lb05-charger/README.md) |
| InfluxDB-Schema, Wiederholung bei Schreibfehlern, Batterie- und Kühlhaus-Zuordnung (Vorschlag der Teamabstimmung) | Dominik Zach | offen | [Teamabstimmung](docs/planing/LB05-Teamabstimmung.md) |

## LB03 starten

Zusätzliche lokale Weboberfläche: [EnergyTwin.Web](src/EnergyTwin.Web/README.md).
Die Anlagenübersicht zeigt für die Vorführung eine kompakte Anlagenbilanz, den Status der vier Gerätetypen und erkannte Störungen.
Live-Messwerte, Zeitdiagramme, Bedienung und Startwerte stehen auf den einzelnen Simulatorseiten.
Die Fehlerdiagnose verweist auf betroffene Instanzen. Die Anlagenleiste steuert einen per MQTT bestätigten Master.

Einrichtung und vollständige Startfolge: [`docker/README.md`](docker/README.md).
Nach einmaliger Einrichtung von `docker/.env`, aus dem Repository-Root:

```powershell
docker compose --env-file docker/.env -f docker/docker-compose.yml up -d --wait --wait-timeout 180
.\start-all.ps1 -Autostart -NoClient -WeatherMqtt
# Anschließend in einem weiteren Terminal:
dotnet run --no-build --project src/ModbusRabbitGateway
```

Management: <http://localhost:15672>; MQTT: `127.0.0.1:1883`, Abo `energytwin/#`.
Zugangsdaten stehen ausschließlich in der lokalen `docker/.env`.
`-WeatherMqtt` aktiviert den zusätzlichen Wetterstrom für Salzburg, Wien, Innsbruck, Tamanrasset und Neumayer III.
Geräte verwenden weiterhin HTTP. Für gespeicherte Wetterstände im Viewer die sechs konkreten Topics aus dem
[Wettervertrag](docs/Wetter-Nachrichtenvertrag-LB03.md) abonnieren. Ohne `-WeatherMqtt` bleibt der bisherige Wetterstart erhalten.
Der [Docker-Funktionsnachweis](docs/nachweise/2026-11-08-docker-alexander/README.md) belegt den Empfang aller vier Geräte.

PV, Kühlhaus und Ladesäule lassen sich alternativ als Linux-Container betreiben; Image-Build,
Port-Veröffentlichung und Blazor-Verwaltung stehen im [PV-](docker/README.md#pv-simulator-im-container-lb04),
[Kühlhaus-](docker/README.md#kuehlhaus-simulator-im-container-lb04) und
[Ladesäulen-Abschnitt](docker/README.md#ladesaeulen-simulator-im-container-lb04) der Docker-Anleitung. Für die
Kühlhaus- und Ladesäulen-Containerläufe liegt noch kein Nachweis vor.

Viewer einrichten und Werteverläufe auswählen: [MQTT-Explorer-Anleitung](docs/viewer/README.md).
Die Diagramme verwenden reale Empfangszeit; virtuelle Zeit und Qualität stehen im JSON.

## Aufbau

```
src/
  SimCore.Contracts/       DTOs und Interfaces (WeatherData, IWeatherService, TimeState, ISimClock) – keine Abhängigkeiten
  SimCore.Time/            virtuelle Zeit, Uhrenabgleich (MasterClock, SyncedClock, TimeState als Gerade)
  SimCore.TimeSync/        TCP-Zeitverteilung (JSON-Zeilen, Port 5100)
  Modbus.Contracts/        gemeinsamer Registerkopf 0–19, Registerpläne je Gerät, Codec
  Shared.Config/           Pfade (docs/data), Konfigurationshilfen
  Shared/                  geräteunabhängig: CSV-Writer, Balken, Jahreszeiten/Wetter/Einstrahlung
  Devices.Common/          Zeitanbindung, StepScheduler, Modbus-Server, Wetter-Client/Feed, Konsolenhilfen
  SimulationMaster/        Master: Pause, Tempo, Neustart, Status
  WeatherSimulator/        HTTP-Wetterdienst; optional MQTT mit Master-Zeit, fünf Standorte und regionale Klimaprofile
  ModbusDiagnosticClient/  Register lesen/schreiben, Fehler anzeigen
  Modbus.Client/           Modbus-TCP-Client (Verbindung, Fehlerübersetzung) für Diagnose-Client und Gateway
  ModbusRabbitGateway/     LB03: Geräte über Modbus lesen, nach Nachrichtenvertrag per MQTT an RabbitMQ veröffentlichen
  Devices/PvSimulator/       PV-Anlage
  Devices/BatterySimulator/  Batteriespeicher
  Devices/DualPortCharger/   DC-Ladesäule mit zwei Ladepunkten
  Devices/KuehlhausSimulator/       Kühlhaus (Industrieverbraucher, viertes Feldgerät)
tests/
  SimCore.Tests/            Zeit, Uhrenabgleich, TCP (54)
  Devices.Common.Tests/     Gerätezeit, Modbus-Server, Registercodec, Wetter-Feed (51)
  FieldDevices.Tests/       PV, Batterie und Kühlhaus: Modbus, Optionen, Standalone-Lauf (62)
  ModbusDiagnosticClient.Tests/  Client gegen echten Modbus-Server (28)
  Weather.Tests/            Reproduzierbarkeit, Regionalmodelle und Optionen (18 Prüffälle; aktueller Lauf offen)
  ModbusRabbitGateway.Tests/  Gateway: Dekodierung, Qualität, Schlüssel, Optionen, gegen echten Modbus-Server
  TelemetryPersistence.Tests/ LB05: Geräte-Mapper und Ladesäulen-Zuordnung (30)
```

Die Projekte bilden getrennte Bibliotheksschichten: `SimCore.Contracts` ist abhängigkeitsfrei; `SimCore.Time`
und `SimCore.TimeSync` bauen darauf auf. `Modbus.Contracts` verwendet die Verträge, aber keine Zeitverteilung.
`Devices.Common` bündelt Zeit-, Wetter- und Modbus-Anbindung; `Modbus.Client` wird von Diagnose-Client und Gateway
genutzt. EasyModbusTCP.NETCore liegt in `Devices.Common` und `Modbus.Client`; die einzelnen `.csproj` nennen die
maßgeblichen direkten Abhängigkeiten.

## Startreihenfolge

Alle Befehle aus dem Repository-Hauptordner (`dotnet-energy-twin-alpha/`). Jedes Programm in einem eigenen Terminal.

**Ein Befehl für alles** (Windows, PowerShell 5.1 oder 7):

```powershell
# baut die Solution und öffnet sieben Fenster: Wetter, Master, PV, Batterie, Ladesäule, Kühlhaus, Diagnose-Client
.\start-all.ps1

# Alternativ mit sofort laufendem Master und ohne Diagnose-Client
.\start-all.ps1 -Autostart -NoClient
```

Das Skript baut zuerst, wartet auf Wetter (8080) und Master (5100) und startet dann die Geräte. Ohne
`-Autostart` startet der Master pausiert; die Leertaste im Master-Fenster setzt die Zeit in Gang. Das Skript
aktiviert Master-MQTT für die Weboberfläche, sobald der lokale Broker erreichbar ist. Ist ein Port
bereits belegt, wird das zugehörige Programm nicht doppelt gestartet. Wenn die Ausführung von Skripten gesperrt ist:

```powershell
powershell -ExecutionPolicy Bypass -File .\start-all.ps1
```

Manuell (ohne Skript), jeweils in einem eigenen Terminal:

```bash
# 1. Wettersimulator (HTTP 8080)
dotnet run --project src/WeatherSimulator

# 2. Simulations-Master (TCP 5100, startet pausiert)
dotnet run --project src/SimulationMaster -- --speed 600

# 3. Feldgeräte (Modbus-Ports ab 1502, je Gerät eigener Port)
dotnet run --project src/Devices/PvSimulator -- --id PV-01
dotnet run --project src/Devices/BatterySimulator -- --id BAT-01 --modbus-port 1503
dotnet run --project src/Devices/DualPortCharger -- --id DC-01 --modbus-port 1504
dotnet run --project src/Devices/KuehlhausSimulator -- --id KH-01

# 4. Modbus-Diagnose-Client
dotnet run --project src/ModbusDiagnosticClient -- --port 1502

# 5. Modbus–RabbitMQ-Gateway (LB03, liest PV 1502, Batterie 1503, Charger 1504, Kühlhaus 1505 → MQTT 127.0.0.1:1883)
#    Zugangsdaten über ENERGYTWIN_MQTT_USER/ENERGYTWIN_MQTT_PASSWORD oder docker/.env; ohne Broker: --console
dotnet run --project src/ModbusRabbitGateway
```

PV, Batterie und Charger haben jeweils den Geräte-Standardport 1502, das Kühlhaus 1505. Für den gemeinsamen
Aufbau setzen die obigen Befehle und das Startskript Batterie auf 1503 und Charger auf 1504. So kollidieren die Ports nicht.

Im Master mit **Leertaste** starten; danach `+`/`-` für das Tempo, `1`–`4` für Jahreszeiten-Neustart, `Q` zum Beenden.
Die Geräte verbinden sich beim Start mit `127.0.0.1:5100` und wiederholen das automatisch, solange der Master fehlt.

### Demo-Ablauf

1. Wetter und Master starten, Master mit Leertaste fortsetzen.
2. Feldgeräte starten: Anzeige zeigt „synchron“, Tempo und Modellzeit des Masters.
3. Im Master Tempo ändern (`+`/`-`) und pausieren – alle Geräte folgen ohne Zeitsprung, Modbus bleibt erreichbar.
4. Client: `read`, `write leistungsgrenze 60`, im PV-Gerät prüfen; `watch` zeigt wechselnde Werte.
5. Master `N` oder `1`–`4`: alle Geräte übernehmen die neue virtuelle Zeit (neuer Lauf).
6. Wettersimulator beenden ⇒ PV, Batterie, Ladesäule und Kühlhaus melden nach 3 Fehlversuchen sichtbar „WETTER: NICHT ERREICHBAR“, letztes
   Wetter bleibt.
7. Kühlhaus: `T` öffnet die Tür (Temperatur steigt), `S` ändert die Solltemperatur, `F` löst einen Kompressorausfall
   aus, `R` quittiert ihn; der Diagnose-Client `--port 1505` zeigt dieselben Werte.
8. Alle Programme mit `Q` bzw. Strg+C beenden.

## Schnittstellen

| Schnittstelle | Transport | Standard | Details |
|---|---|---|---|
| Zeitverteilung Master → Geräte | TCP, JSON je Zeile | `127.0.0.1:5100` | [`src/SimCore.TimeSync/README.md`](src/SimCore.TimeSync/README.md) |
| Wetter für Geräte | HTTP GET `/weather`, Standortkatalog `/locations` | `http://127.0.0.1:8080` | [`src/WeatherSimulator/README.md`](src/WeatherSimulator/README.md) |
| Geräteregister | Modbus TCP, Holding Registers 0–59 | `127.0.0.1:1502` ff. | Registerplan im README des jeweiligen Geräts, Laufkennung 50–59 in [`Modbus.Contracts`](src/Modbus.Contracts/README.md#laufkennung-holding-registers-5059-lb05) |
| Geräte-/Wetterdaten für Viewer | MQTT über RabbitMQ | `127.0.0.1:1883` | [Gerätevertrag](docs/Nachrichtenvertrag-LB03.md), [Wettervertrag](docs/Wetter-Nachrichtenvertrag-LB03.md) |

**Registerkopf (Adressen 0–19) für alle Geräte:** Typ, Geräte-Nummer, Zustand, Fehlercode, Leistung (Float32, positiv = Aufnahme),
kumulierte Energie, Modellzeit (UInt32, Sekunden seit 1970), Lauf, Sequenz, Zeitstatus, läuft, Tempo, Ein/Aus (schreibbar),
Reset (schreibbar), letzter Schreibfehler und dessen Adresse. Gerätespezifische Register ab 20.
Mehrteilige Werte: zwei Register, höherwertiges Wort zuerst. Details: [`src/Modbus.Contracts/README.md`](src/Modbus.Contracts/README.md).

## Konfiguration

Startoptionen und Defaults stehen in den Modul-READMEs. RabbitMQ benötigt lokale Zugangsdaten in `docker/.env`
(Vorlage: [`docker/.env.example`](docker/.env.example)); Gateway und Wetter-MQTT verwenden dieselbe Datei oder
`ENERGYTWIN_MQTT_USER`/`ENERGYTWIN_MQTT_PASSWORD`. Einzelheiten zur Priorität:
[`Shared.Config`](src/Shared.Config/README.md). Secrets bleiben außerhalb der Versionierung.
CSV-Ausgaben landen standardmäßig in `docs/data/`, unabhängig vom Startordner.

`skills/` enthält die versionierten Skills. `.claude/`, `.opencode/` und `graphify-out/` sind lokale, ignorierte
Ordner; sie werden bei einem frischen Checkout nicht mitgeliefert. Der lokale Graph dient zur Navigation und
muss nach relevanten Änderungen neu indiziert werden.

## Tests

```bash
dotnet build EnergyTwin.sln
dotnet test tests/SimCore.Tests
dotnet test tests/Devices.Common.Tests
dotnet test tests/FieldDevices.Tests
dotnet test tests/ModbusDiagnosticClient.Tests
dotnet test tests/Weather.Tests
dotnet test tests/ModbusRabbitGateway.Tests
dotnet test tests/TelemetryPersistence.Tests
dotnet test tests/SimulationMaster.Tests
```

Letzter Lauf aller acht Projekte am **2026-12-13**, einzeln: alle grün (Devices.Common 59, FieldDevices 62,
ModbusDiagnosticClient 28, ModbusRabbitGateway 58, SimCore 65, SimulationMaster 11, TelemetryPersistence 30, Weather 18).

Die Testprojekte werden **einzeln** gestartet: Mehrere binden echte TCP-Ports, deshalb kann `dotnet test EnergyTwin.sln`
wegen konkurrierender Ports scheitern. Letzter dokumentierter Gesamtstand am **2026-11-08: 258/258**, siehe
[Susannes Journal](docs/development-journal/susanne-lastowicka.md). Danach wurden sieben regionale/Options-Prüffälle
ergänzt und die Wetterübersteuerung angepasst. Der erweiterte Bestand wurde gebaut, aber noch nicht erneut als
Unit-Tests ausgeführt. Die Zahlen im Projektbaum beschreiben den Testbestand, keinen aktuellen Lauferfolg.

Vorhandene Funktionsnachweise: [alle vier Geräte bis RabbitMQ](docs/nachweise/2026-11-08-docker-alexander/README.md)
und [Wetter-MQTT einschließlich Pause und Wiederanlauf](docs/nachweise/2026-11-08-wetter-mqtt/README.md).
Beide nennen Aufbau, Datum und Prüfgrenzen; eine interaktive Gesamtvorführung bleibt offen.

Pflicht-Tests laut Aufgabenstellung: Zeitsteuerung des Masters (`tests/SimCore.Tests`) und Reproduzierbarkeit des
Wetters (`tests/Weather.Tests`). Dazu Gerätezeit/Modbus (`Devices.Common.Tests`), PV/Batterie/Kühlhaus
(`FieldDevices.Tests`) und der Diagnose-Client (`ModbusDiagnosticClient.Tests`).

## Entwicklungsjournale

`docs/development-journal/alexander-lux.md`, `dominik-Zach.md`, `susanne-lastowicka.md`.
Teamregeln und Architekturdetails: [`AGENTS.md`](AGENTS.md).

## Bekannte Einschränkungen

- Das Kühlhaus ist das vierte Feldgerät. Das Wetter ist
  für PV, Batterie, Ladesäule und Kühlhaus angebunden; ohne Wettersimulator rechnen sie mit festen Werten
  (PV lokales Wetter, sonst 20 °C, Kühlhaus lokales Tagesprofil).
- Die Registerpläne stehen in den READMEs der Geräte; Änderungen daran mit den jeweiligen Verantwortlichen abstimmen.
- SRS und Geräte-Nachrichtenvertrag für LB03 sind Entwürfe; Teamabstimmung und abschließender Akzeptanzabgleich bleiben offen.

Vorheriger Viewer-Planungsstand: [Archiv](docs/archive/2026-11-08-viewer-einrichtung.md).
