# LB05 – Nachweis DC-Ladesäule

**Datum:** 2026-12-13 · **Verantwortlich:** Susanne Lastowicka · **Ergebnis:** Eine echte RabbitMQ-Nachricht der Ladesäule wurde bis zu genau einem InfluxDB-Punkt verfolgt. Der Punkt war nach einem Neustart des Datenbankcontainers mit demselben Volume unverändert abfragbar. Eine ungültige Nachricht wurde gemeldet, ohne den Worker anzuhalten.

Deckt die Punkte 2–4 aus Abschnitt 4 der Aufgabe für die DC-Ladesäule ab. Punkt 1 (alle vier Pflichtgeräte) steht aus, bis PV, Batterie und Kühlhaus ihre Feldzuordnung und Laufkennung haben.

## Reproduzieren

Vom Repository-Hauptordner mit Python 3, .NET 10 und laufender Linux-Docker-Engine. Die lokalen Images `rabbitmq:4.4.0-management` und `influxdb:2.9.1` werden verwendet, nichts wird heruntergeladen.

```powershell
dotnet build EnergyTwin.sln
python docs/verification/lb05-charger/probe.py --log-dir <eigener-protokollordner> --invalid-message --restart-influx
```

Die Probe startet eigene Container auf freien Loopback-Ports, mit frischem Testbucket und Zugangsdaten nur für diesen Lauf. Danach startet sie ohne sichtbare Konsole: Worker, Master (Start `2026-01-15 06:00`, Tempo 600), Ladesäule `DC-01` (Seed 42, ohne Wetter) und Gateway (Intervall 1 s). Ein unabhängiger MQTT-Empfänger liest `energytwin/devices/DC-01/measurements` und wählt Nachrichten mit Laufkennung, `good/running` und Wirkleistung ungleich 0. Am Ende beendet die Probe nur ihre eigenen Prozesse und Container. Laufende Team-Container und `Live-Sim-Data` bleiben unberührt.

## Nachricht bis zum Messpunkt

Abfrage: [`query.flux`](query.flux), gefiltert nach Gerät, Master-Sitzung und Lauf über einen Zeitraum in **virtueller Zeit** (±1 h um den Punkt).

| Attribut | RabbitMQ-Nachricht | InfluxDB-Punkt |
|---|---|---|
| Gerät | `deviceId` = `DC-01` | Tag `device_id` = `DC-01` |
| Simulationszeit | `simTime` = `2026-01-15T07:37:30` | `_time` = `2026-01-15T07:37:30Z` |
| Messwert | `wirkleistung` = 150, `unit` = `kW` | Field `wirkleistung` = 150 (Einheit kW laut [Feldliste](../../contracts/Zeitreihenvertrag-LB05.md#feldliste-dc-ladesäule)) |
| Lauf | `masterSession` = `fc45d267-f90a-407f-a8b3-ee3c77549525`, `runId` = 1 | Tags `master_session` = `fc45d267f90a407fa8b3ee3c77549525`, `run_id` = `1` |
| Sequenz / Qualität | `seq` = 21, `quality` = `good` | Fields `seq` = 21, `quality` = `good` |
| Nachrichtenkennung | `DC-01:fc45d267f90a407fa8b3ee3c77549525:1:1768462650:21` | Field `message_id` gleich |

Weiteres Feld im Punkt: `kumulierte_energie` = 25 kWh. Die Probe vergleicht die Werte automatisch und verlangt genau einen Punkt mit dieser Nachrichtenkennung.

## Neustart der Datenbank

Nach dem Abgleich beendete die Probe alle schreibenden Prozesse. Dann startete sie den InfluxDB-Container mit `docker restart` neu; die Volume-Zuordnung von `/var/lib/influxdb2` war vorher und nachher gleich. Dieselbe Abfrage lieferte danach einen identischen Datensatz.

## Fehlerfall: ungültige Nachricht

Die Probe veröffentlichte mit QoS 1 eine Nachricht ohne gültige Messwertliste auf `energytwin/devices/DC-01/measurements`. Der Worker meldete „Ungültige Telemetrie-Nachricht verworfen (Abo energytwin/devices/+/measurements)“ und quittierte die Nachricht. Er lief weiter, die Zahl der gespeicherten Punkte stieg danach von 17 auf 18.

## Grenzen dieses Nachweises

- Nur die DC-Ladesäule. PV, Batterie und Kühlhaus liefern noch keine Laufkennung, ihre Feldzuordnungen fehlen.
- Die vorübergehend unerreichbare Datenbank ist nicht geprüft. Der Worker beendet sich derzeit bei einem Schreibfehler ohne Quittierung (siehe [Wetter-Nachweis](../lb05-weather-pilot/README.md)); automatische Wiederholung ist noch nicht umgesetzt.
- Isolierter Testbucket statt `Live-Sim-Data`, weil der Worker den Produktivbucket noch verweigert.
- Die Protokolle der Prozesse liegen nur im lokalen Protokollordner, nicht im Repository.
