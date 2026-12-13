# LB05 – isolierte Nachweise für Wetter und PV

**Datum:** 2026-12-12 · **Ergebnis:** Ein echter Salzburger Wetterpunkt wurde unabhängig aus RabbitMQ abgefangen und in InfluxDB mit genau einem Punkt derselben Nachrichtenkennung abgeglichen.

## Reproduzieren

Vom Repository-Hauptordner mit Python 3, .NET 10 und laufender Linux-Docker-Engine. Die lokalen Images `rabbitmq:4.4.0-management` und `influxdb:2.9.1` werden verwendet; das Skript lädt keine Images herunter. Der Protokollordner muss zur eigenen Arbeitsumgebung gehören.

```powershell
dotnet build EnergyTwin.sln
python docs/verification/lb05-weather-pilot/probe.py --log-dir <eigener-protokollordner>
python docs/verification/lb05-weather-pilot/probe.py --log-dir <eigener-protokollordner> --reject-first-write --restart-influx
python docs/verification/lb05-weather-pilot/probe.py --log-dir <eigener-protokollordner> --pv
python docs/verification/lb05-weather-pilot/probe.py --log-dir <eigener-protokollordner> --pv --pv-history
python docs/verification/lb05-weather-pilot/probe.py --log-dir <eigener-protokollordner> --weather-export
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

Die erweiterte Probe löst zwei gleichartige HTTP-401-Ablehnungen aus. Der Leitstand zeigt in **Fehlerdiagnose → Datenspeicherung** erst die aktive Störung, nach erfolgreicher Wiederzustellung einen zusammengefassten Fehlereintrag und eine separate Wiederherstellung. Das Log bleibt nach Leitstand-Neustart und bei gestoppter InfluxDB lesbar.

## PV über Modbus, Gateway und RabbitMQ

`--pv` startet statt des Wettersimulators die PV `PV-71` und das Gateway. Ein unabhängiger Empfänger liest `energytwin/devices/PV-71/measurements`. Die Probe beobachtet eine Wiederholung, schreibt die Leistungsbegrenzung über den bisherigen Modbus-Registerzugang auf 55 %, startet den Master mit derselben Modellzeit neu und startet danach die PV bei weiter pausiertem Master neu. Für die beiden pausierten Läufe vergleicht sie die vollständige Menge erwarteter Nachrichtenkennungen mit den InfluxDB-Zeilen. Danach startet sie einen laufenden Master und gleicht einen positiven Abschnittszähler ab.

Am 2026-12-13 enthielt InfluxDB über den gemeinsamen FC03-Pfad genau drei erwartete Stände um `2020-03-20T12:00:00Z`, alle in Laufnummer `1`. Die wiederholte MQTT-Abfrage erzeugte keinen zusätzlichen Punkt. Die aktuelle Probe prüft zusätzlich, dass die Änderung in der Pause als Ereignis mit 100 → 55 % bei unveränderter Modellzeit gespeichert wird.

| Beobachtung | Master-Sitzung | PV-Sitzung | Leistungsbegrenzung | Wirkleistung | Abschnittsenergie |
|---|---|---|---:|---:|---:|
| Ausgangsstand in der Pause | A | X | 100 % | −7,5 kW | 0 kWh |
| Master-Neustart | B | X | 55 % | −5,5 kW | 0 kWh |
| PV-Neustart bei pausiertem Master | B | Y | 100 % | −7,5 kW | 0 kWh |
| Laufender Master, `2020-03-20T12:04:38Z` | C | Y | 100 % | −7,5 kW | 0,125 kWh |

Die Kürzel stehen für unterschiedliche, im Probelauf verglichene UUIDs. Die Probe belegt den Transport auch für einen positiven Zählerstand, aber keine vollständige Energiebilanz, keinen Altgeräte-Mischbetrieb, keinen kombinierten Lauf mit den anderen Pflichtgeräten und keinen PV-Wiederanlauf nach Schreibablehnung. Der frühere FC04-Pilot wurde durch diesen Nachweis ersetzt; seine zusätzlichen Stände bei gleicher Modellzeit waren noch kein eigener Ereignisstrom.

## Wetterexport im Leitstand

`--weather-export` startet zusätzlich den Leitstand auf einem eigenen Loopback-Port. Er erhält nur ein temporäres Lesetoken für den Testbucket. Die Probe vergleicht dieselbe unabhängig beobachtete Wetter-MQTT-Nachricht in InfluxDB und im NDJSON-Download: Standort, Lauf, Zeitstempel, Temperatur, Einstrahlung, Modus und Zustand. Geprüft sind auch Download-Header, leere Treffer für andere Läufe bzw. Standorte, inklusive Unter- und exklusive Obergrenze, `400` bei ungültigen Filtern, `503` ohne Lesetoken und `502` bei Ablehnung durch InfluxDB.

## PV-Historie und Export im Leitstand

`--pv --pv-history` nutzt den gleichen isolierten PV-Lauf und gleicht echte PV-Messpunkte mit dem NDJSON-Download ab: Prozesskennung, Modellzeit, Leistung, Leistungsgrenze und Abschnittsenergie. Die Probe prüft Lauftrennung, Gerätefilter, inklusive Unter-/exklusive Obergrenze, ungültige Filter sowie fehlende und abgelehnte Lesetoken. Der Leitstand erhält kein Schreibtoken und verwendet einen temporären Instanzspeicher. Optional prüft `--pv-history-browser <Pfad-zu-Edge>` mit Node.js (ab Version 22) auch die Bedienung und Darstellung der PV-Seite in einem separaten Browserprofil.

## Gemeinsamer Geräte- und API-Probelauf

Die Exportproben prüfen zusätzlich die Änderungszeilen: `--pv --pv-history` mit einer echten Modbus-Änderung und Trennung der Läufe bei gleicher Modellzeit; `--weather-export` mit einem echten Wetterpunkt als Ausgangswert und kontrollierten MQTT-Nachrichten für zwei Temperaturänderungen am selben Zeitstempel. Letztere werden nach Worker-Neustart und wiederholten Nachrichten genau einmal exportiert. Die interaktive Wettersteuerung wurde dabei nicht bedient.

`python docs/verification/lb05-weather-pilot/probe.py --devices-api --log-dir <eigener-protokollordner>` startet alle vier Pflichtgeräte am selben Master. Am 2026-12-13 stimmten je Gerät ein unabhängig beobachteter MQTT-Messpunkt, der InfluxDB-Testbucket und die JSON-Antwort bei Nachrichtenkennung, Modellzeit und Feldwerten überein. Das ist ein Transportnachweis, kein Test der vollständigen Energiebilanz oder des Produktivbetriebs.

Mit `--devices-browser <Pfad-zu-Edge>` (Node.js ab Version 22) speichert die Probe zusätzlich Screenshots im Protokollordner. Die abgelegten Nachweise zeigen die [Swagger-Übersicht](../../screenshots/swaggerUI/swagger-geraete.png) und echte HTTP-200-Antworten für [Batterie](../../screenshots/swaggerUI/swagger-battery.png) und [Kühlhaus](../../screenshots/swaggerUI/swagger-cold_room.png).
