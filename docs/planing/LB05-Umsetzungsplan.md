# LB05 – Umsetzungsplan für die offenen Punkte

**Stand:** 2026-12-13. Grundlage: Aufgabe 05, [Zeitreihenvertrag](../contracts/Zeitreihenvertrag-LB05.md), [Teamabstimmung](LB05-Teamabstimmung.md) und [Wetter-Pilot](../verification/lb05-weather-pilot/README.md).

Die Reihenfolge folgt den Abhängigkeiten. Alles setzt auf [`src/TelemetryPersistence`](../../src/TelemetryPersistence/README.md) auf, es gibt keinen zweiten Schreibpfad. Wer welchen Teil übernimmt, bleibt offen und wird im Team festgelegt.

**PV-Integration:** Die PV-Punkte aus Phase 1–3 (gemeinsame Laufkennung, Abschnittsenergie über Modbus und `IDeviceFieldMap`) sind umgesetzt. Der [isolierte Ende-zu-Ende-Nachweis](../verification/lb05-weather-pilot/README.md#pv-über-modbus-gateway-und-rabbitmq) deckt den PV-Teil von Phase 5 ab, nicht den Gesamtlauf. Der optionale Wetterexport ist separat geprüft.

## Phase 0: Offene Entscheidungen klären (blockiert alles)

**Stand 2026-12-13:** Die Fragen 22–24 und die Registerbelegung 50–59 sind entschieden und im [Zeitreihenvertrag](../contracts/Zeitreihenvertrag-LB05.md#teamentscheidungen-vom-2026-12-13) eingetragen; der Vertrag ist abgestimmt. Offen ist nur noch die Frist im Moodle-Kurs.

- Die Fragen 22–24 aus der [Teamabstimmung](LB05-Teamabstimmung.md) entscheiden:
  - Laufkennung im Gerätestand.
  - Kompatibilität alter und neuer Geräte.
  - Wer wählt welche Messwerte?
- Die Frist im Moodle-Kurs prüfen.
- **Fertig, wenn:** die Entscheidungen im Zeitreihenvertrag stehen und sein Status von „Entwurf“ auf „abgestimmt“ wechselt.

## Phase 1: Gemeinsame Schnittstelle

**Stand 2026-12-13:** Punkte 1–4 umgesetzt. Register 50–59 in `Modbus.Contracts`, Schreiben unter der Lesesperre der Bibliothek in `Devices.Common`, PV und Ladesäule binden die Sitzung an den Modellstand. Gateway mit erneutem Lesen und den optionalen Feldern `masterSession` und `messageId`. Offen: Batterie und Kühlhaus übergeben ihre Sitzung noch nicht an `HeaderValues`.

1. `masterSession` und `runId` in die Modbus-Register aufnehmen. Die Adressen 0–49 bleiben unverändert.
2. Konsistenzprüfung beim Laufwechsel einbauen: erneut lesen, danach eine Lücke kenntlich machen.
3. Gateway: `masterSession` und eine stabile Nachrichtenkennung als optionale Felder in `schemaVersion: 1` ergänzen. Altgeräte bleiben im Viewer sichtbar.
4. Unit-Tests ergänzen, darunter einen Master-Wechsel bei gleicher Laufnummer. [Nachrichtenvertrag](../contracts/Nachrichtenvertrag-LB03.md) und READMEs aktualisieren.

## Phase 2: Feldlisten für die vier Pflichtgeräte (parallel zu Phase 1)

**Stand 2026-12-13:** Feldlisten für DC-Ladesäule und PV im [Zeitreihenvertrag](../contracts/Zeitreihenvertrag-LB05.md#messwertauswahl). Der PV-Abschnittszähler steht in Register 39–40. Offen: Batterie und Kühlhaus (Dominik).

- Für PV, Batterie, Ladesäule und Kühlhaus je eine Feldliste mit Begründung, Einheiten und Zählerbedeutung festlegen. Die PV-Liste steht schon im Vertrag.
- Die Registerpläne in den Geräte-READMEs sind die Quelle. Es werden nicht alle Register gespeichert.
- Den PV-Abschnittszähler über Modbus ausgeben.

## Phase 3: Persistenz ausbauen

**Stand 2026-12-13:** Gemeinsamer `DeviceMessageMapper` mit den Qualitätsregeln aus Punkt 1 sowie `PvFieldMap` und `ChargerFieldMap` umgesetzt. Offen: Feldzuordnungen für Batterie und Kühlhaus, Diagnose- und Änderungsereignisse, Punkte 2–4 (Schema, Wiederholung, Compose).

1. Geräte-Mapper je Quelle in `TelemetryPersistence` registrieren. Qualitätsregeln aus dem Vertrag umsetzen:
   - Ohne Modellzeit oder Laufkennung kein Punkt.
   - `stale` und `masterLost` sind Diagnoseereignisse.
   - `invalidValue` ist eine Lücke, nie 0 kW.
2. Schema im `InfluxHttpWriter` ausbauen: Punktidentität aus Quelle, Lauf und Simulationszeit sowie idempotentes Schreiben.
3. Wiederholung bei vorübergehenden Schreibfehlern mit Wartezeit statt Worker-Abbruch. Quittiert wird erst nach bestätigtem Schreiben. Ein Betriebslog fasst gleichartige Fehler zusammen und protokolliert keine Zugangsdaten.
4. Compose: Bucket `Live-Sim-Data` und Token-Einrichtung ergänzen, `docker/.env.example` und `docker/README.md` anpassen. Startreihenfolge und kontrolliertes Beenden dokumentieren.

## Phase 4: Tests

**Stand 2026-12-13:** `tests/TelemetryPersistence.Tests` besteht; geprüft sind Geräte-Mapper, Ladesäulen-Zuordnung, Punktidentität und ungültige Nachrichten (30 Tests). Alle acht Testprojekte einzeln grün, Build ohne Fehler und Warnungen. Offen: Tests für Schreibadapter, Wiederholung und Quittierung sowie für die übrigen Feldzuordnungen.

- Neues Testprojekt `tests/TelemetryPersistence.Tests`. Es prüft Mapper, Punktidentität, ungültige Nachrichten, Wiederholung und Quittierung nur nach Erfolg.
- Bestehende Testprojekte einzeln starten, wegen der gemeinsam genutzten TCP-Ports.
- `dotnet build EnergyTwin.sln` muss ohne Fehler und Warnungen laufen.

## Phase 5: Nachweise nach Abschnitt 4 der Aufgabe

Das vorhandene `probe.py` aus dem Wetter-Pilot dient als Vorlage.

**Stand 2026-12-13:** [Nachweis DC-Ladesäule](../verification/lb05-charger/README.md) mit den Punkten 2–4 bestanden: Nachricht bis zum Punkt, Neustart mit demselben Volume, ungültige Nachricht. Offen: Punkt 1 mit allen vier Geräten und der Fehlerfall „Datenbank vorübergehend unerreichbar“, beides abhängig von den übrigen Feldzuordnungen bzw. der Wiederholungslogik.

1. Gesamtstart mit RabbitMQ, Worker, InfluxDB und allen vier Geräten. Eine Abfrage belegt, dass jedes Gerät Daten liefert.
2. Eine echte RabbitMQ-Nachricht bis zum gespeicherten Punkt verfolgen: Gerätekennung, Wert, Einheit, Simulationszeit. Die Abfrage und ein kurzer Nachweis kommen ins Repo.
3. InfluxDB-Container neu starten und denselben Punkt mit demselben Volume abfragen.
4. Fehlerfall: ungültige Nachricht und vorübergehend unerreichbare Datenbank. Beobachtetes Verhalten und Einschränkungen dokumentieren.

## Phase 6: Dokumentation und Abgabe

**Stand 2026-12-13:** Schema der Ladesäule (Bucket, Measurement, Tags, Fields, Typen, Einheiten, Zeitstempel, Wiederempfang, wiederholte Läufe) im [Zeitreihenvertrag](../contracts/Zeitreihenvertrag-LB05.md#influxdb-abbildung-dc-ladesäule). SRS-Abschnitt 10, zentrale README mit Beitragsübersicht und `AGENTS.md` nachgeführt. Offen: Schema der übrigen Geräte, Journale der anderen, Commit, Tag `lb05-2026`, Push und Leserechte.

- Schemadokument mit Bucket, Measurements, Tags, Fields, Datentypen, Einheiten, UTC-Format, Präzision und Aufbewahrung. Ergänzt wird, was beim Wiederempfang passiert und wie sich wiederholte Läufe verhalten.
- SRS, README und `AGENTS.md` aktualisieren, die Beiträge jeder Person sichtbar machen und alle Journale ergänzen.
- Commit, annotierten Tag `lb05-2026` und Push. Dabei die Leserechte für das Lehrendenkonto prüfen.

## Zusatz, nur bei verbleibender Zeit

Downsampling, PV-Historie im Leitstand, Swagger und Export (Vertrag Punkte 20–23). Die Aufgabe nennt sie nicht als Pflicht.

## Hauptrisiken

- Phase 1 blockiert den Gerätepfad. Als Rückfall lassen sich die Mapper zuerst gegen den bestehenden Nachrichtenvertrag bauen. Ohne eindeutige Laufkennung ist das jedoch nur eine Zwischenlösung.
- Ohne Frist im Moodle-Kurs ist der Zeitplan unklar.
