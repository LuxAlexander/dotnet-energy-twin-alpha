# LB05 – isolierter Wetter-Pilot

**Datum:** 2026-12-12 · **Ergebnis:** Ein echter Salzburger Wetterpunkt wurde unabhängig aus RabbitMQ abgefangen und in InfluxDB mit genau einem Punkt derselben Nachrichtenkennung abgeglichen.

## Reproduzieren

Vom Repository-Hauptordner mit Python 3, .NET 10 und laufender Linux-Docker-Engine. Die lokalen Images `rabbitmq:4.4.0-management` und `influxdb:2.9.1` werden verwendet; das Skript lädt keine Images herunter. Der Protokollordner muss zur eigenen Arbeitsumgebung gehören.

```powershell
dotnet build EnergyTwin.sln
python docs/verification/lb05-weather-pilot/probe.py --log-dir <eigener-protokollordner>
python docs/verification/lb05-weather-pilot/probe.py --log-dir <eigener-protokollordner> --reject-first-write --restart-influx
```

Die Probe startet zwei eigene Container auf dynamischen Loopback-Ports mit frischem Testbucket und temporären Zugangsdaten. Sie startet echte Master-, Wetter- und Worker-Prozesse ohne sichtbare Konsole. Ein unabhängiger MQTT-Empfänger beobachtet eine Nachricht auf `energytwin/weather/salzburg/measurements`. Die Flux-Abfrage filtert nach Laufkennung und gleicht Nachrichtenkennung, exakte Modellzeit und Werte ab. Die Einheiten werden an der Quelldefinition geprüft; in InfluxDB sind sie durch das Feldschema festgelegt. Die Probe beendet nur ihre eigenen Prozesse und Container. `Live-Sim-Data` wird nicht angesprochen.

## Beobachteter Datensatz

| Attribut | Beobachteter Wert |
|---|---|
| Standort / Lauf | `salzburg` / `1` |
| Master-Sitzung | `33833e9cbf104b34876bdc3a3aeccf17` |
| Nachrichtenkennung | `bc7b007ad3074d0980a08915773dc0ea:4` |
| Modellzeit | `2020-03-20T12:00:08.01159Z` |
| Lufttemperatur | 9,9 °C |
| Einstrahlung | 153,4 W/m² |
| Herkunft / Zustand | `automatic` / `PartlyCloudy` |

## Schreibablehnung, Wiederzustellung und Containerneustart

Im erweiterten Lauf antwortete InfluxDB mit dem absichtlich falschen Testtoken mit `HTTP 401`. Der Worker beendete sich mit Exitcode `1`, ohne die fehlgeschlagene Nachricht zu quittieren; in InfluxDB war sie zu diesem Zeitpunkt nicht vorhanden. Nach dem Beenden des einzigen Wetter-Publishers zählte RabbitMQ fünf bereitstehende Nachrichten für die feste Worker-Client-ID.

Mit dem gültigen Token und derselben Client-ID schrieb der neu gestartete Worker den vorher beobachteten Salzburger Punkt `e9da68f102ab485b843cc93c73c1faf9:4` um `2020-03-20T12:00:06.094488Z` genau einmal. Danach wurden Worker und Wetter beendet. Der InfluxDB-Testcontainer startete mit unveränderten Volume-Zuordnungen neu; die anschließende Abfrage gab ohne schreibenden Prozess denselben Datensatz zurück.

**Prüfgrenze:** Der Wetterpfad ist optional und ersetzt nicht den LB05-Nachweis aus Modbus für die vier Pflichtgeräte. Geprüft wurde eine Schreibablehnung mit manuellem Worker-Neustart, kein Ausfall des Brokers, kein Datenbank-Netzwerkausfall im Schreibmoment und kein Bestätigungsverlust nach bereits erfolgreichem Schreiben. Automatische Wiederholungslogik, interaktive Bedienung und Unit-Tests waren nicht Teil der Probe.
