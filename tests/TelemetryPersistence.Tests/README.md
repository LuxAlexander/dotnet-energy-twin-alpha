# TelemetryPersistence.Tests

**Zweck:** Tests des LB05-Persistenzdienstes (`src/TelemetryPersistence`).
**Verantwortlich:** je Testklasse die Person, die den geprüften Teil verantwortet; `ChargerMappingTests`: Susanne Lastowicka
**Basis aus LB01:** –

## Ausführen

```
dotnet test tests/TelemetryPersistence.Tests
```

Ohne Netzwerk, Broker oder InfluxDB.

## Tests

| Klasse | Prüft |
|---|---|
| `ChargerMappingTests` | Gateway-Nachricht der Ladesäule (vom echten `MessageBuilder`) → InfluxDB-Punkt: Measurement `charger`, Tags `device_id`/`master_session`/`run_id`, Zeitstempel = Modellzeit · Felder und Typen nach der Feldliste, ausgeschlossene Felder fehlen · SOC nur bei angestecktem Fahrzeug · Altgerät ohne Laufkennung, `standalone`, `masterLost`, `noTime`, `stale` ⇒ kein Punkt · `invalidValue` ⇒ Lücke statt 0, Qualität im Punkt · gleicher Stand und Änderung bei gleicher Modellzeit ⇒ kein zweiter Punkt · Master-Wechsel bei gleichem Lauf und gleicher Zeit ⇒ eigener Punkt · Gerätetyp ohne Zuordnung ⇒ kein Punkt · Punktidentität: Wiederzustellung nach Worker-Neustart ergibt denselben Punkt, wiederholter Lauf über denselben Zeitraum einen eigenen, Tags enthalten nur Gerät, Sitzung und Lauf · ungültig: kein JSON, falsche Schemaversion, unbekannte Qualität oder unbekannter Grund, ungültige Geräte-ID, fehlende Messwerte, doppelter oder fehlender Schlüssel, Zustand keine Ganzzahl, falsches Topic, falsche Einheit, gefälschte `messageId` |

Ergebnis am 2026-12-13: 30 von 30 bestanden.

Noch offen (andere Verantwortliche): Schreiben im InfluxDB-Schema, Wiederholung bei Schreibfehlern, Quittierung nur nach Erfolg im Worker, Feldzuordnungen von PV, Batterie und Kühlhaus.

## Bekannte Probleme
- Keine.
