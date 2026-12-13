# Modbus.Contracts

**Zweck:** Vertrag der Modbus-Register aller Geräte: gemeinsamer Registerkopf (Adressen 0–19), Bereich für gerätespezifische
Register (20–49), Laufkennung (50–59, LB05), Datentypen und Codierung, `RegisterPlan` mit Prüfung und Markdown-Ausgabe.
Keine Netzwerkabhängigkeit.
**Verantwortlich:** Susanne Lastowicka
**Basis aus LB01:** –

## Bausteine

| Klasse | Aufgabe |
|---|---|
| `CommonRegisters` | Adressen und Definitionen des Kopfs 0–19, Bereichsgrenzen (`SpecificStart` 20, `SpecificEnd` 50), Laufkennung (`MasterSession` 50, `StateCounterBegin` 58, `StateCounterEnd` 59), `TotalRegisters` 60, `LegacyRegisters` 50 |
| `RegisterDefinition` | Ein Eintrag: Adresse, Name, Typ (`UInt16`, `UInt32`, `Float32`), Zugriff, Einheit, Skalierung, Schreibbereich, `Labels` (Klartext zu Zahlenwerten); `Validate(wert)` |
| `ChargerRegisters`, `PvRegisters`, `BatteryRegisters`, `KuehlhausRegisters` | Adressen und `RegisterPlan` der Geräte (Säule 20–37, PV 20–48, Batterie 20–43, Kühlhaus 20–31); gemeinsam von Gerät und Diagnose-Client benutzt |
| `RegisterPlans` | `For(DeviceType)` liefert den Plan zum Gerätetyp (Charger, PV, Batterie, Industrieverbraucher); weitere Gerätetypen dort eintragen; Wind (Typ 4) hat derzeit keinen Plan |
| `RegisterPlan` | Kopf + gerätespezifische Register; prüft Überschneidungen, `Find(adresse)`, `ToMarkdown()` für die Geräte-README |
| `RegisterCodec` | Wert ↔ Register: Float32/UInt32 Big-Endian, höherwertiges Wort zuerst; Modellzeit als Sekunden seit 1970; Guid ↔ 8 Register (`EncodeGuid`/`DecodeGuid`) |
| `DeviceType`, `OperatingState`, `TimeStatus`, `WriteError` | Enums der Kopfregister |

## Gemeinsamer Registerkopf (Holding Registers, 0-basierte Protokolladressen)

| Adresse | Name | Typ | Zugriff |
|---|---|---|---|
| 0 | Gerätetyp (1 PV, 2 Batterie, 3 Charger, 4 Wind, 5 Industrieverbraucher) | UInt16 | lesen |
| 1 | Geräte-Nummer (Zahl am Ende der Geräte-ID) | UInt16 | lesen |
| 2 | Betriebszustand (0 Aus, 1 Bereit, 2 Betrieb, 3 Störung) | UInt16 | lesen |
| 3 | Fehlercode (0 = kein Fehler, sonst gerätespezifisch) | UInt16 | lesen |
| 4–5 | Wirkleistung kW (positiv = Aufnahme, negativ = Abgabe) | Float32 | lesen |
| 6–7 | Kumulierte Energie kWh | Float32 | lesen |
| 8–9 | Modellzeit, Sekunden seit 1970-01-01 00:00 (ohne Zeitzone) | UInt32 | lesen |
| 10 | Lauf (ändert sich bei Neustart im Master) | UInt16 | lesen |
| 11 | Sequenznummer (wächst mit neuer Modellzeit) | UInt16 | lesen |
| 12 | Zeitstatus (0 keine Zeit, 1 synchron, 2 standalone, 3 Master verloren) | UInt16 | lesen |
| 13 | Simulation läuft (1/0) | UInt16 | lesen |
| 14–15 | Tempo | Float32 | lesen |
| 16 | Ein/Aus | UInt16 | lesen/schreiben (0, 1) |
| 17 | Fehler zurücksetzen (Schreiben von 1) | UInt16 | lesen/schreiben |
| 18 | Letzter Schreibfehler (0 ok, 1 nicht beschreibbar, 2 ungültiger Wert, 3 unvollständig) | UInt16 | lesen |
| 19 | Adresse des letzten Schreibzugriffs | UInt16 | lesen |

## Laufkennung (Holding Registers 50–59, LB05)

Abgestimmt am 2026-12-13 im [Zeitreihenvertrag](../../docs/contracts/Zeitreihenvertrag-LB05.md#registererweiterung-für-die-laufkennung).
Die Register gehören nicht zum `RegisterPlan`, sind nur lesbar und werden von `ModbusDeviceServer` (`src/Devices.Common`) gefüllt.

| Adresse | Name | Typ | Zugriff |
|---|---|---|---|
| 50–57 | Master-Sitzung des dargestellten Stands (Guid, Bytes in Textreihenfolge, je Register höherwertiges Byte zuerst; alle 0 = keine Sitzung) | 8 × UInt16 | lesen |
| 58 | Stand-Zähler Anfang (wächst bei jeder Änderung des Registerinhalts, 0 wird übersprungen) | UInt16 | lesen |
| 59 | Stand-Zähler Ende (gleich Register 58, wenn der Stand vollständig ist) | UInt16 | lesen |

Beispiel: Sitzung `00112233-4455-6677-8899-aabbccddeeff` steht als `0x0011, 0x2233, …, 0xEEFF` in 50–57.
Ein Gerät, das keine Sitzung übergibt, liefert in 50–57 nur Nullen und gilt als Altgerät: Es bleibt live sichtbar, wird aber nicht historisiert.

Mindestanforderungen der Aufgabenstellung (Betriebszustand, Fehlercode, Wirkleistung, Energie, Zeit/Sequenz, Ein/Aus, Sollwert,
Reset) sind damit abgedeckt; der Sollwert liegt im gerätespezifischen Bereich ab 20. Jedes Gerät belegt dort mindestens drei Werte.
Abweichung von der ersten Planung (Kopf 0–9, spezifisch 10–29): 0–9 reichten für Pflichtinhalt plus Zeit und Steuerung nicht.

## Konfiguration
Keine. Host, Port und Unit-ID legt jedes Gerät fest (`Devices.Common.Modbus.ModbusOptions`).

## Bedienung / Start
Bibliothek ohne eigenes Programm.

## Schnittstellen
Benutzt von `Devices.Common` (Server), `Modbus.Client`, `ModbusDiagnosticClient` und `ModbusRabbitGateway`
(Dekodieren, Plan über `RegisterPlans.For`). Neues Gerät: `new RegisterPlan(DeviceType.X, "Name", spezifischeRegister)`.

## Tests
`tests/Devices.Common.Tests` (`RegisterCodecTests`, `ModbusDeviceServerTests`), `tests/ModbusDiagnosticClient.Tests`.

## Bekannte Probleme
- Registerpläne für PV, Batterie, Charger und Kühlhaus sind vorhanden. Änderungen am gemeinsamen Kopf oder
  gerätespezifischen Plänen mit den jeweiligen Verantwortlichen abstimmen.
- Das Vorzeichen der Wirkleistung (positiv = Aufnahme) ist für Erzeuger (PV, Wind) gewöhnungsbedürftig: dort negative Werte.
- Skalierung (`Scale`) ist vorgesehen, aktuell nutzen alle Register Rohwert = technischer Wert.

