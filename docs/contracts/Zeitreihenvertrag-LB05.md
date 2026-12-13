# Zeitreihenvertrag LB05 – Messwerte der vier Pflichtgeräte und des Wetters

**Status:** Gemeinsame Schnittstelle am 2026-12-13 abgestimmt. Alle vier Pflichtgeräte sind im [gemeinsamen Probelauf](../verification/lb05-weather-pilot/README.md#gemeinsamer-geräte--und-api-probelauf) bis InfluxDB-Testbucket und Geräte-API geprüft. Produktivbetrieb bleibt offen.

## Teamentscheidungen vom 2026-12-13

| Frage | Entscheidung |
|---|---|
| **22. Laufwechsel** | Angenommen. `masterSession`, `runId` und Modellzeit gehören zum selben berechneten Gerätestand und werden mit ihm über Modbus gelesen, nicht aus einem separaten Master-Status abgeleitet. Ist eine Lesung nicht eindeutig, liest das Gateway einmal erneut. Bleibt sie uneindeutig, wird die Messung nicht historisiert und die Lücke kenntlich gemacht. |
| **23. Kompatibilität** | Angenommen. Adressen 0–49, MQTT-Topics und LB03-Pflichtfelder bleiben unverändert. `masterSession` und eine stabile Nachrichtenkennung kommen als optionale Felder in `schemaVersion: 1`. Altgeräte bleiben im Viewer sichtbar, werden ohne eindeutige Laufkennung aber nicht historisiert. Pflichtfelder werden die Metadaten erst mit einer neuen Vertragsversion. |
| **24. Messwertauswahl** | Angenommen. Gemeinsam sind Gerätekennung, virtuelle Messzeit, Lauf, Sequenz und Qualität. Alexander legt PV und Wetter fest, Susanne die DC-Ladesäule, Dominik Batterie und Kühlhaus, jeweils mit Feldliste, Einheiten, Zählerbedeutung und Begründung. Es werden nicht alle Register gespeichert. Wetter ersetzt kein Pflichtgerät. |

### Registererweiterung für die Laufkennung

Die gemeinsame Erweiterung schließt an den bisherigen Bereich an; bereits belegte Adressen bleiben unverändert.

| Adresse | Name | Typ | Zugriff |
|---|---|---|---|
| 50–57 | `masterSession` (Guid, 16 Byte in 8 Wörtern) | 8 × UInt16 | lesen |
| 58 | Stand-Zähler Anfang | UInt16 | lesen |
| 59 | Stand-Zähler Ende | UInt16 | lesen |

**Konsistenzprüfung:**

1. Das Gerät erhöht vor jeder Aktualisierung des Gerätestands Register 58, schreibt dann alle Register und setzt zuletzt Register 59 auf denselben Wert.
2. Das Gateway liest die Adressen 0–59 in einem Modbus-Aufruf. Es übernimmt die Lesung nur, wenn 58 und 59 übereinstimmen.
3. Stimmen sie nicht überein, liest das Gateway einmal erneut. Bleibt die Lesung uneindeutig, wird sie nicht historisiert und als Lücke gekennzeichnet.

Ein Gerät ohne gültige Werte in 50–59 gilt als Altgerät: live sichtbar, ohne LB05-Historisierung. Abnahme: Master A, Lauf 1 → Master B, Lauf 1, während das Gateway weiterliest; kein Wert aus A landet in B.

**Umsetzung (2026-12-13):** Bei der Umsetzung zeigte sich, dass die Zähler allein nicht genügen. Das Gateway liest 58 und 59 erst nach den Daten, ein Schreibvorgang, der vollständig während der Lesung abläuft, bliebe unentdeckt. Deshalb schreibt `ModbusDeviceServer` jeden Stand zusätzlich unter der internen Sperre, unter der EasyModbus eine Leseanfrage beantwortet. Damit ist jede Lesung von 0–59 vollständig; die Zähler bleiben als Kontrolle und für Geräte ohne diese Zusage. Der Zähler wächst bei jeder Änderung des Registerinhalts, auch bei gleicher Modellzeit. Die Guid steht in Textreihenfolge in 50–57, je Register das höherwertige Byte zuerst. Das Gateway übernimmt die Kennung als optionale Felder `masterSession` und `messageId` ([Nachrichtenvertrag §3](Nachrichtenvertrag-LB03.md#3-messwertnachricht)). PV, DC-Ladesäule, Batteriespeicher und Kühlhaus liefern die Laufkennung.

## Bestätigte Anforderungen und Entscheidungen

- **PV-Historie:** Ertrag je Tag und Lauf abfragen und erklären können, warum die Anlage trotz Einstrahlung wenig oder nicht einspeist. Quelle ist der bestehende Datenweg PV → Modbus → Gateway → RabbitMQ. Maßgeblich sind [PV-Registerplan](../../src/Devices/PvSimulator/README.md#modbus-registerplan) und [Gerätenachrichtenvertrag](Nachrichtenvertrag-LB03.md).
- **Wetterhistorie:** Im selben Umsetzungsschritt ergänzen, obwohl sie laut Aufgabenblatt optional ist. Eigene Messreihe nach Standort aus dem vorhandenen [Wetter-MQTT-Strom](Wetter-Nachrichtenvertrag-LB03.md). Sie beschreibt das vom Wetterdienst veröffentlichte Wetter, nicht den Übernahmezeitpunkt in der PV. Die an der PV beobachtete Einstrahlung bleibt deshalb in der PV-Historie.
- **Lauf:** `masterSession` und `runId` identifizieren gemeinsam einen Simulationslauf. Läufe mit gleichem virtuellem Zeitraum bleiben getrennt abfragbar und werden nicht überschrieben. `runId` allein genügt nicht, da ein neuer Masterprozess wieder bei Lauf 1 beginnt. Wetter liefert beide Werte direkt; PV und Ladesäule liefern sie über das Geräte-Gateway aus dem [Modbus-Stand](#registererweiterung-für-die-laufkennung).
- **Konsistenz beim Laufwechsel:** Die Laufkennung gehört zum berechneten Gerätestand, nicht zu einem separat beobachteten Master-Status. Ist eine Lesung beim Übergang nicht eindeutig, liest das Gateway erneut. Bleibt die Zuordnung unklar, wird die Messung nicht historisiert; die entstehende Lücke wird kenntlich gemacht. Die Konsistenzprüfung mit Stand-Zähler in den Registern 58 und 59 ist unter [Registererweiterung](#registererweiterung-für-die-laufkennung) festgelegt.
- **Kompatible Einführung und spätere Standardfelder:** Abgestimmt ist eine additive Erweiterung: bisherige Modbus-Adressen und MQTT-Topics bleiben erhalten; `masterSession` und eine stabile Nachrichtenkennung sind zunächst optionale Metadaten in `schemaVersion: 1`. Ein Altgerät bleibt live sichtbar, seine Daten ohne eindeutige Laufkennung werden jedoch nicht historisiert. Die Metadaten können später zu Pflichtfeldern des gemeinsamen Standardvertrags werden. Dafür die Vertragsversion explizit weiterentwickeln, Viewer und weitere Empfänger mitmigrieren und den Mischbetrieb prüfen; keine neuen Pflichtfelder stillschweigend in Version 1 einführen.
- **PV-Laufenergie:** Die PV liefert einen eigenen Energiezähler in kWh. Ein neuer Master-Lauf oder PV-Prozess startet einen neuen Zählerabschnitt. Die Kennung `pvSessionId` unterscheidet PV-Prozesse; ein PV-Neustart beendet nur den alten PV-Abschnitt, nicht den gemeinsamen Master-Lauf. Die Summe der letzten gültigen Zählerstände je Abschnitt ergibt die belegte Energie des Laufs. Fehlt etwa der Schlussstand nach einem Absturz, wird die Abdeckung als möglicherweise unvollständig ausgewiesen. Der bestehende Gesamtzähler behält seine Bedeutung.
- **Messreihen:** Je Gerätetyp ein Measurement mit mehreren Messwerten pro Gerätestand. Wetter erhält ein eigenes Measurement mit einer Reihe je Standort und Lauf. Separate Reihen je Messgröße wurden für diesen Anwendungsfall nicht gewählt, weil zusammengehörige PV-Werte gemeinsam ausgewertet werden sollen.
- **Wiederholung:** Wiederzustellungen erzeugen keine zusätzlichen Messpunkte. Bei PV ist ein gültiger Stand zu einer neuen Gerätezeit auch bei gleichen Werten ein neuer Messpunkt. Wetter wird je Standort beim ersten Stand des Laufs, bei einer neuen beobachteten Modellstunde oder bei einer Änderung der ausgewählten Werte beziehungsweise des Modus gespeichert. Es gibt keine zusätzliche numerische Schwelle. Bei identischer virtueller Zeit bleiben beobachtete fachliche Änderungen als separate Ereignisse einzeln abfragbar; die Messzeit wird dafür nicht verschoben.
- **Änderungen in der Pause:** Ein unveränderter Stand erzeugt weder einen weiteren Messpunkt noch ein Ereignis. Eine beobachtete Änderung (z. B. Wettertemperatur oder PV-Leistungsgrenze) erzeugt ein Ereignis mit Quelle, Lauf, virtueller Zeit, altem und neuem Wert sowie stabiler Ereigniskennung. Ereignisse fließen nicht als zusätzliche physische Messpunkte in Energie- oder Stundenaggregate ein. Die nach einem Eingriff neu berechnete PV-Leistung folgt erst mit dem nächsten Modellschritt. Zwischen zwei Gateway-Abfragen liegende Zwischenstände sind nicht zwingend sichtbar; die Ereignisse sind kein vollständiges Bedienprotokoll.
- **Schreibfehler und Protokoll:** Bei vorübergehenden InfluxDB-Fehlern mit Wartezeit erneut versuchen und, soweit das Empfangsmodell es unterstützt, erst nach bestätigtem Schreiben quittieren. Wiederzustellungen dürfen keine zusätzlichen Punkte erzeugen. Für LB05 ist keine weitere lokale Warteschlange vorgesehen. Relevante Zustandswechsel und Fehler werden einmal erfasst, im Betriebslog abgelegt und in der bestehenden Fehlerdiagnose unter „Datenspeicherung“ angezeigt. Wiederholte gleichartige Fehler innerhalb desselben Ausfalls werden zusammengefasst; die Wiederherstellung wird separat protokolliert. Das Betriebslog muss ohne InfluxDB lesbar bleiben und einen Neustart des Leitstands überstehen. Keine Zugangsdaten, Roh-Payloads oder erfolgreichen Einzelmesspunkte protokollieren.
- **Empfang:** Eigenständig startbarer Persistenzdienst mit MQTTnet, QoS 1 und fester Client-ID für eine fortsetzbare Broker-Sitzung. Viewer und Webempfang behalten ihre unabhängigen Abonnements. Wiederaufnahme und manuelle Quittierung sind gegen den Projektbroker zu prüfen; Daten, die das Gateway wegen Brokerausfalls nie veröffentlicht hat, lassen sich dadurch nicht nachholen.
- **Gerätequalität:** `stale` und `masterLost` als Diagnoseereignisse erfassen, nicht als neue Messpunkte. Bei `invalidValue` gültige Felder mit Qualitätskennzeichen behalten und fehlende Werte als Lücke behandeln, nie als null Kilowatt. `standalone` nicht dem gemeinsamen Master-Lauf zuordnen. Ohne gültige Modellzeit kein Zeitreihenpunkt. Bewusste Pause und echte Gerätestörung sind kein Datenqualitätsfehler. Für die Energiebilanz einen eingefrorenen Zähler nicht als bestätigten Endstand werten und fehlende Abdeckung kenntlich machen.
- **Aufbewahrung und Langzeitdaten:** Die LB05-Rohdaten liegen im eigenen Bucket `Live-Sim-Data`, getrennt von der Demo und ohne automatische Löschfrist. Ein InfluxDB-Task erzeugt automatisch verdichtete Reihen, löscht aber keine Rohdaten. Ein verlustfreies Rohdatenarchiv ist vorerst nicht vorgesehen. Testläufe werden bei Bedarf bewusst anhand ihrer eindeutigen Laufkennung aus Rohdaten und zugehörigen Aggregaten entfernt; eine automatische Rohdatenlöschung gehört nicht zu LB05.
- **Auflösung der Langzeitdaten:** PV soll in virtuellen Minuten aufgelöst sein und zusätzlich Stunden- und Tageswerte erhalten. Wetter beginnt bei virtuellen Stundenwerten. Das ist keine Garantie für lückenlose Minuten- oder Stundenwerte: Der Datenweg speichert beobachtete Zustände und erfindet keine Messpunkte. Eine Datenmengen- oder Altersschwelle ist vorerst nicht festgelegt.
- **PV-Historienansicht:** Auf der PV-Seite lassen sich Simulation und virtueller Zeitraum auswählen. Der Abschnitt „Historie“ zeigt erzeugte Energie und Leistung; Lücken und möglicherweise unvollständige Abdeckung werden sichtbar gemacht. Eine eigene Wetter-Historienseite ist für LB05 nicht vorgesehen. Die dokumentierten InfluxDB-Abfragen und Funktionsnachweise bleiben unabhängig von der Webansicht.
- **Web-API als LB05-Zusatz:** Nach dem Pflichtnachweis lokale, versionierte Lese-Endpunkte für Simulationen sowie PV- und Wetterhistorie im Leitstand ergänzen. OpenAPI und Swagger UI dokumentieren die Endpunkte. Leitstand und API nutzen dieselbe serverseitige Abfragelogik; InfluxDB-Zugangsdaten bleiben serverseitig. Keine Steuer- oder Löschendpunkte und kein Durchreichen beliebiger Datenbankabfragen. REST/Swagger ist laut Aufgabenblatt keine LB05-Pflicht.
- **Vollständiger Export pro Simulation:** PV und Wetter getrennt über `/api/v1/simulations/{simulationId}/pv/export` und `/api/v1/simulations/{simulationId}/weather/export` ausgeben. Ohne weitere Filter liefert jeder Export alle gespeicherten Messpunkte und fachlichen Änderungsereignisse seines Typs für den gewählten Lauf; mit optionalen Filtern lässt er sich nach Quelle und virtueller Zeit eingrenzen. NDJSON zeilenweise streamen. Keine Verdichtung für den vollständigen Export und kein unbeschränkter Export über alle Läufe.

## Messwertauswahl

| Quelle | Historienfrage | Ausgewählte Werte |
|---|---|---|
| PV | Wie viel Energie hat diese PV-Anlage im gewählten Zeitraum erzeugt? | `wirkleistung` (kW, negativ bei Einspeisung), `tagesenergie`, `kumulierte_energie` und neuer Laufenergiezähler (kWh) |
| PV | Warum war die Einspeisung geringer als erwartet? | `einstrahlung` (W/m²), `leistungsbegrenzung`, `verschmutzung`, `alterung` (%), `nennleistung` (kW), `modultemperatur`, `aussentemperatur` (°C), `netzspannung` (V), `betriebszustand` und `fehlercode` (Codes ohne Einheit) |
| Wetter | Welches Wetter wurde am Standort im selben Lauf veröffentlicht, und war es automatisch oder manuell? | `irradiation_w_m2` (W/m²), `temperature_c` (°C), `condition` (Wetterzustand), `mode` (automatisch/manuell), Standortkennung |

| DC-Ladesäule | Wie viel Energie hat die Säule im gewählten Zeitraum aus dem Netz bezogen? | `wirkleistung` (kW, positiv = Aufnahme), `kumulierte_energie` (kWh) |
| DC-Ladesäule | Warum wurde langsamer geladen als möglich oder ein Fahrzeug abgewiesen? | `leistungsgrenze_der_saeule` (kW), je Ladepunkt `punkt_n_zustand`, `punkt_n_leistung` (kW), `punkt_n_soc` (%), `punkt_n_temperatur` (°C), dazu `warteschlange`, `abgewiesene_fahrzeuge` (Fahrzeuge), `betriebszustand` und `fehlercode` (Codes ohne Einheit) |

| Batteriespeicher | Wie viel Energie hat der Speicher im gewählten Zeitraum geladen und entladen? | `wirkleistung` (kW, positiv = Laden), `kumulierte_energie` und `entladene_energie` (kWh) |
| Batteriespeicher | Warum wurde weniger geladen oder entladen als vorgegeben? | `ladezustand_soc` (%), `temperatur` (°C), `leistungssollwert` (kW), `betriebsmodus`, `geraetezustand`, `betriebszustand` und `fehlercode` (Codes ohne Einheit), `vollzyklen`, `kapazitaet` (kWh), `max_ladeleistung` und `max_entladeleistung` (kW), `soc_minimum` und `soc_maximum` (%) |

| Kühlhaus | Wie viel elektrische Energie hat der Kühlraum im gewählten Zeitraum aufgenommen? | `wirkleistung` (kW, positiv = Aufnahme), `kumulierte_energie` (kWh), `laufzeit` (h) |
| Kühlhaus | Warum lief der Kompressor länger als erwartet? | `raumtemperatur`, `solltemperatur` und `aussentemperatur` (°C), `tuer`, `kompressor`, `betriebszustand` und `fehlercode` (Codes ohne Einheit), `kaelteleistung` (kW) |

Tempo und Modbus-Schreibdiagnose gehören nicht zur PV-Verlaufsauswahl; Wind, Niederschlag, Bewölkung und Sonnenhöhe nicht zur ersten Wetterauswahl. Geräte-ID, Simulationszeit, Sequenz und Qualität gehören unabhängig von der Messwertauswahl zum Geräteschema.

### InfluxDB-Abbildung PV

`PvFieldMap` verwendet denselben `DeviceMessageMapper` wie die Ladesäule. Die bisher freien PV-spezifischen Holding Registers 39–40 enthalten `abschnittsenergie` (Float32, kWh), 41–48 die `pvSessionId`. Der alternative FC04-Pilot ist nicht Teil dieser Umsetzung. Im Measurement `pv` bilden `device_id`, `master_session`, `run_id`, `pv_session` und der virtuelle UTC-Zeitstempel die Punktidentität. Codes und `seq` sind Integer, Energie, Leistung und übrige Messwerte Floats; `message_id`, `quality` und `quality_reason` sind Text. Die Feldliste oben legt die Einheiten fest. Der Worker speichert je Prozessabschnitt nur neue Modellzeit. Ein neuer Prozess im selben Lauf darf bei gleicher Modellzeit einen neuen Abschnitt beginnen; eine reine Sollwertänderung in der Pause erzeugt dagegen keinen weiteren Messpunkt.

Der [PV-Nachweis](../verification/lb05-weather-pilot/README.md#pv-über-modbus-gateway-und-rabbitmq) liest aus einem Testbucket. Der [lesende Wetterexport](../../src/EnergyTwin.Web/README.md#wetterexport-lb05-pilot) bleibt davon unabhängig und liefert Wetteränderungen aus `weather_changes`.

Die [PV-Historie im Leitstand](../../src/EnergyTwin.Web/README.md#pv-historie-und-export-lb05-pilot) und die [Geräte-API mit Swagger](../../src/EnergyTwin.Web/README.md#gerätehistorie-als-json-und-swagger-lb05) lesen Messpunkte aus dem Testbucket. Die NDJSON-Exporte enthalten zusätzlich die gespeicherten PV- beziehungsweise Wetteränderungen.

### Feldliste DC-Ladesäule

Festgelegt am 2026-12-13 von Susanne Lastowicka (Frage 24). Quelle ist der [Registerplan der Ladesäule](../../src/Devices/DualPortCharger/README.md#registerplan); die Schlüssel sind die stabilen `key`-Werte aus dem [Nachrichtenvertrag](Nachrichtenvertrag-LB03.md) (§3.2). Ladepunkt `n` ist 1 oder 2.

| Schlüssel | Register | Einheit | Art | Begründung |
|---|---|---|---|---|
| `wirkleistung` | 4–5 | kW | Momentanwert | Netzleistung beider Ladepunkte, positiv = Aufnahme. Grundlage für Lastgang und Spitzenlast |
| `kumulierte_energie` | 6–7 | kWh | Zähler | Bezogene Netzenergie beider Punkte, Bedeutung siehe [Zählerbedeutung](#zählerbedeutung-dc-ladesäule) |
| `leistungsgrenze_der_saeule` | 20–21 | kW | Sollwert | Gemeinsames Budget beider Punkte (50–350 kW). Erklärt, warum zwei Fahrzeuge zusammen nicht mehr bekommen. Eine Änderung in der Pause ist ein Ereignis, kein Messpunkt |
| `punkt_n_zustand` | 22, 29 | Code | Zustand | 0 frei, 1 angesteckt, 2 lädt, 3 fertig, 4 Störung. Zeigt Belegung und Ladevorgänge |
| `punkt_n_leistung` | 23–24, 30–31 | kW | Momentanwert | Mittlere Netzleistung des Punkts im letzten Schritt. Zeigt, wie sich das Budget aufteilt |
| `punkt_n_soc` | 25–26, 32–33 | % | Momentanwert | Ladezustand des Fahrzeugs. Erklärt sinkende Leistung über die Ladekurve. **Nur speichern, wenn der Punkt angesteckt, ladend oder fertig ist (Zustand 1–3).** Sonst liefert das Register 0, das ist kein Messwert, sondern eine Lücke |
| `punkt_n_temperatur` | 27–28, 34–35 | °C | Momentanwert | Temperatur von Kabel und Stecker. Ab 60 °C wird die Leistung gedrosselt, ab 80 °C stört der Punkt |
| `warteschlange` | 36 | Fahrzeuge | Momentanwert | Wartende Fahrzeuge. Zeigt Engpässe |
| `abgewiesene_fahrzeuge` | 37 | Fahrzeuge | Zähler | Fahrzeuge, die nach Ablauf der Wartezeit weggefahren sind. Bedeutung wie beim Energiezähler; Sättigung bei 65535 |
| `betriebszustand` | 2 | Code | Zustand | 0 Aus, 1 Bereit, 2 Betrieb, 3 Störung. Zeigt, ob die Säule ausgeschaltet oder gestört war |
| `fehlercode` | 3 | Code | Zustand | Bitmaske: Bit 0 = Punkt 1 gestört, Bit 1 = Punkt 2 gestört |

**Nicht gespeichert:**
- `ein_aus` (16): steckt schon in `betriebszustand` (Aus).
- `tempo` (14–15): beschreibt den Ablauf der Simulation, nicht die Säule.
- `letzter_schreibfehler` und `adresse_des_letzten_schreibzugriffs` (18–19): Diagnose des Modbus-Zugriffs, kein Verlauf.
- Laufkennung, Modellzeit, Sequenz und Qualität gehören zum gemeinsamen Geräteschema und stehen nicht in dieser Liste.

#### Zählerbedeutung DC-Ladesäule

- `kumulierte_energie` und `abgewiesene_fahrzeuge` zählen seit dem Start des Säulenprozesses. Sie laufen bei einem Neustart im Master und bei einem neuen Master-Prozess weiter und werden nur beim Neustart der Säule auf 0 gesetzt.
- **Energie eines Laufs:** Innerhalb eines Laufs (`masterSession` + `runId`) bildet jeder Säulenprozess einen Abschnitt. Ein neuer Abschnitt beginnt, wenn der Zählerstand gegenüber dem vorigen Messpunkt sinkt. Je Abschnitt zählt der letzte minus den ersten gültigen Stand. Die Summe der Abschnitte ist die belegte Energie des Laufs. Energie vor dem ersten gespeicherten Punkt eines Abschnitts fehlt; die Abdeckung gilt dann als möglicherweise unvollständig.
- **Einschränkung:** Die Säule hat keine eigene Prozesskennung wie die PV (`pvSessionId`). Ein Neustart wird nur am sinkenden Zählerstand erkannt. Liegt der neue Stand beim ersten gespeicherten Punkt schon über dem alten, bleibt der Neustart unerkannt. Bei den üblichen Abfrageintervallen von einigen Sekunden ist das unwahrscheinlich; reicht das nicht, bekommt die Säule eine eigene Prozesskennung im Registerplan.
- Bei `uncertain/stale` oder `bad/masterLost` steht der Zähler. Ein solcher Stand ist kein bestätigter Endstand (siehe Gerätequalität).

#### InfluxDB-Abbildung DC-Ladesäule

Umgesetzt in `DeviceMessageMapper` und `ChargerFieldMap` ([TelemetryPersistence](../../src/TelemetryPersistence/README.md#gerätetelemetrie-lb05-phase-3)), nachgewiesen im [Ladesäulen-Nachweis](../verification/lb05-charger/README.md).

| Element | Festlegung | Begründung |
|---|---|---|
| Bucket | Vorgesehen `Live-Sim-Data` ohne Löschfrist; bis zur Freigabe des Produktivbuckets ein separater Testbucket | Läufe sollen dauerhaft abfragbar bleiben. Eine Aufbewahrungsfrist misst InfluxDB an der realen Uhr, nicht an der Modellzeit: Ein Lauf mit virtuellem Zeitraum weit vor heute würde bei einer Frist sofort verworfen |
| Measurement | `charger` | Je Gerätetyp ein Measurement; zusammengehörige Werte eines Gerätestands stehen in einem Punkt |
| Tags | `device_id`, `master_session` (GUID ohne Bindestriche), `run_id` | Wenige, stabile Werte, nach denen gefiltert wird. Sitzung und Lauf trennen wiederholte Läufe über denselben virtuellen Zeitraum |
| Fields | Feldliste oben; Float für Leistungen (kW), Energie (kWh), SOC (%), Temperaturen (°C) und Leistungsgrenze (kW); Integer für Zustände, Fehlercode und Fahrzeugzahlen; dazu `seq` (Integer), `message_id`, `quality`, `quality_reason` (Text) | Messwerte ändern sich mit jedem Punkt. `seq`, `message_id` und Qualität wären als Tag bei jeder Nachricht eine neue Reihe |
| Einheiten | fest im Schema (Tabelle oben), nicht im Punkt; der Mapper lehnt Nachrichten mit abweichender Einheit ab | Eine Einheit je Feld; eine stille Umstellung würde alte und neue Werte vermischen |
| Zeitstempel | `simTimeEpoch` der Nachricht, also die Modellzeit des gelesenen Gerätestands, als UTC; Auflösung ganze Sekunden, geschrieben mit Präzision Nanosekunden | Die Abfrage läuft über die virtuelle Zeit. Die reale Abfragezeit `polledAtUtc` wird nicht gespeichert |

**Wiederempfang:** Die Identität eines Punkts ist Measurement + Tags + Zeitstempel. Dieselbe Nachricht erneut (Wiederzustellung, Worker-Neustart) ergibt denselben Punkt mit denselben Werten; InfluxDB überschreibt ihn ohne Änderung. Solange der Worker läuft, speichert er je Gerät und Lauf nur eine neue Modellzeit. Wiederholungen in der Pause erzeugen deshalb keinen Schreibzugriff.

**Wiederholte Läufe:** Frühere Läufe bleiben erhalten. Ein neuer Lauf (`run_id`) oder ein neuer Master-Prozess (`master_session`) schreibt in eine eigene Reihe, auch bei gleichem virtuellen Zeitraum. Eine eindeutige Auswertung filtert deshalb immer auf `master_session` und `run_id`; Beispiel in [`query.flux`](../verification/lb05-charger/query.flux).

**Abfragezeitraum:** `range()` in virtueller Zeit wählen, also den Zeitraum des Laufs, nicht die Wanduhr. Der Lauf beginnt beim Startzeitpunkt des Masters (`--start`).

### Feldliste Batteriespeicher

Festgelegt am 2026-12-13 von Dominik Zach (Frage 24). Quelle ist der [Registerplan des Batteriespeichers](../../src/Devices/BatterySimulator/README.md#modbus-registerplan); die Schlüssel sind die stabilen `key`-Werte aus dem [Nachrichtenvertrag](Nachrichtenvertrag-LB03.md) (§3.2).

| Schlüssel | Register | Einheit | Art | Begründung |
|---|---|---|---|---|
| `wirkleistung` | 4–5 | kW | Momentanwert | Positiv laden, negativ entladen; Grundlage für Lastgang und Energiebilanz |
| `kumulierte_energie` | 6–7 | kWh | Zähler | Geladene Energie seit Programmstart (Kopfzähler) |
| `entladene_energie` | 29–30 | kWh | Zähler | Abgegebene Energie; getrennt vom Ladezähler, sonst keine Bilanz |
| `ladezustand_soc` | 23–24 | % | Momentanwert | Erklärt Lade-/Entladegrenzen und Taper |
| `temperatur` | 25–26 | °C | Momentanwert | Derating ab 45 °C, Abschaltung ab 60 °C |
| `vollzyklen` | 31–32 | – | Zähler | Alterung und Vergleichbarkeit von Läufen |
| `kapazitaet` | 33–34 | kWh | Konfiguration | Ordnet SOC und Energie ein |
| `max_ladeleistung` | 35–36 | kW | Konfiguration | Erklärt Leistungsgrenzen |
| `max_entladeleistung` | 37–38 | kW | Konfiguration | Erklärt Leistungsgrenzen |
| `soc_minimum` | 39–40 | % | Konfiguration | Erklärt, warum nicht weiter entladen wird |
| `soc_maximum` | 41–42 | % | Konfiguration | Erklärt, warum nicht weiter geladen wird |
| `leistungssollwert` | 20–21 | kW | Sollwert | Zeigt manuellen Eingriff; Änderung in der Pause ist ein Ereignis, kein Messpunkt |
| `betriebsmodus` | 22 | Code | Zustand | 0 Auto, 1 Manuell |
| `geraetezustand` | 43 | Code | Zustand | 0 aus, 1 Bereitschaft, 2 lädt, 3 entlädt, 4 Störung, 5 Abkühlung |
| `betriebszustand` | 2 | Code | Zustand | Gemeinsamer Kopfzustand |
| `fehlercode` | 3 | Code | Zustand | 0 keiner, 1 Not-Aus, 2 Überhitzung, 3 Abkühlung |

**Nicht gespeichert:**

- `geladene_energie` (27–28): identisch mit dem Kopfzähler `kumulierte_energie`; doppelte Speicherung vermeiden.
- `ein_aus` (16), `fehler_zuruecksetzen` (17), `letzter_schreibfehler` (18), `adresse_des_letzten_schreibzugriffs` (19): Bedien- oder Modbus-Diagnose, kein Verlauf.
- `tempo` (14–15), `simulation_laeuft` (13): beschreiben die Simulation, nicht das Gerät.

#### Zählerbedeutung Batteriespeicher

- `kumulierte_energie` (geladen) und `entladene_energie` zählen seit dem Start des Batterieprozesses. Ein Neustart des Prozesses setzt sie auf 0; ein Neustart im Master oder ein neuer Master-Prozess lässt sie weiterlaufen.
- **Energie eines Laufs:** Innerhalb eines Laufs (`masterSession` + `runId`) erkennt man einen Abschnitt am sinkenden Zählerstand. Je Abschnitt zählt der letzte minus der erste gültige Stand; die Summe der Abschnitte ist die belegte Energie des Laufs. Energie vor dem ersten gespeicherten Punkt eines Abschnitts fehlt; die Abdeckung gilt dann als möglicherweise unvollständig.
- **Einschränkung:** Der Speicher hat keine eigene Prozesskennung wie die PV (`pvSessionId`). Ein Neustart wird nur am sinkenden Zählerstand erkannt. Liegt der neue Stand beim ersten gespeicherten Punkt schon über dem alten, bleibt der Neustart unerkannt. Reicht das nicht, bekommt der Speicher eine eigene Prozesskennung im Registerplan.
- Bei `uncertain/stale` oder `bad/masterLost` steht der Zähler. Ein solcher Stand ist kein bestätigter Endstand (siehe Gerätequalität).

#### InfluxDB-Abbildung Batteriespeicher

Umgesetzt in `DeviceMessageMapper` und `BatteryFieldMap` ([TelemetryPersistence](../../src/TelemetryPersistence/README.md#gerätetelemetrie-lb05-phase-3)). Datenweg im gemeinsamen Probelauf bis zum Testbucket geprüft.

| Element | Festlegung | Begründung |
|---|---|---|
| Bucket | Vorgesehen `Live-Sim-Data` ohne Löschfrist; bis zur Freigabe des Produktivbuckets ein separater Testbucket | Läufe sollen dauerhaft abfragbar bleiben. Eine Aufbewahrungsfrist misst InfluxDB an der realen Uhr, nicht an der Modellzeit |
| Measurement | `battery` | Je Gerätetyp ein Measurement; zusammengehörige Werte eines Gerätestands stehen in einem Punkt |
| Tags | `device_id`, `master_session` (GUID ohne Bindestriche), `run_id` | Wenige, stabile Werte, nach denen gefiltert wird. Sitzung und Lauf trennen wiederholte Läufe über denselben virtuellen Zeitraum |
| Fields | Feldliste oben; Float für Leistung, Energie, SOC, Temperatur und Konfiguration; Integer für Codes und Modus; dazu `seq` (Integer), `message_id`, `quality`, `quality_reason` (Text) | Messwerte ändern sich mit jedem Punkt. `seq`, `message_id` und Qualität wären als Tag bei jeder Nachricht eine neue Reihe |
| Einheiten | fest im Schema (Tabelle oben), nicht im Punkt; der Mapper lehnt Nachrichten mit abweichender Einheit ab | Eine Einheit je Feld; eine stille Umstellung würde alte und neue Werte vermischen |
| Zeitstempel | `simTimeEpoch` der Nachricht, also die Modellzeit des gelesenen Gerätestands, als UTC; Auflösung ganze Sekunden, geschrieben mit Präzision Nanosekunden | Die Abfrage läuft über die virtuelle Zeit. Die reale Abfragezeit `polledAtUtc` wird nicht gespeichert |
| Wiederempfang | gleiche Identität (Measurement + Tags + Zeitstempel), InfluxDB überschreibt idempotent | Wiederzustellung und Worker-Neustart erzeugen keinen zweiten Punkt |
| Wiederholte Läufe | `master_session` + `run_id` trennen Läufe | Ein neuer Lauf oder Master-Prozess schreibt in eine eigene Reihe, auch bei gleichem virtuellen Zeitraum |

### Feldliste Kühlhaus

Festgelegt am 2026-12-13 von Dominik Zach (Frage 24). Quelle ist der [Registerplan des Kühlhauses](../../src/Devices/KuehlhausSimulator/README.md#registerplan); die Schlüssel sind die stabilen `key`-Werte aus dem [Nachrichtenvertrag](Nachrichtenvertrag-LB03.md) (§3.2). Der Gerätetyp im MQTT-Umschlag ist `IndustrialConsumer`, nicht `Kuehlhaus`.

| Schlüssel | Register | Einheit | Art | Begründung |
|---|---|---|---|---|
| `wirkleistung` | 4–5 | kW | Momentanwert | Elektrische Aufnahme; Lastgang und Energiebilanz |
| `kumulierte_energie` | 6–7 | kWh | Zähler | Aufgenommene elektrische Energie seit Programmstart |
| `solltemperatur` | 20–21 | °C | Sollwert | Erklärt Regelverhalten; Änderung in der Pause ist ein Ereignis |
| `tuer` | 22 | Code | Zustand | 0 zu, 1 offen; offene Tür erklärt Wärmeeintrag |
| `raumtemperatur` | 23–24 | °C | Momentanwert | Kernzustand des Kühlraums |
| `aussentemperatur` | 25–26 | °C | Momentanwert | Vom Gerät gesehene Außentemperatur, nicht das Wettermodell |
| `kompressor` | 27 | Code | Zustand | 0 aus, 1 läuft |
| `kaelteleistung` | 28–29 | kW | Momentanwert | Thermische Leistung; elektrische Leistung steht im Kopf |
| `laufzeit` | 30–31 | h | Zähler | Kompressorlaufzeit seit Programmstart |
| `betriebszustand` | 2 | Code | Zustand | Gemeinsamer Kopfzustand |
| `fehlercode` | 3 | Code | Zustand | 1 Kompressorausfall, 2 Übertemperatur |

**Nicht gespeichert:**

- `ein_aus` (16), `fehler_zuruecksetzen` (17), `letzter_schreibfehler` (18), `adresse_des_letzten_schreibzugriffs` (19): Bedien- oder Modbus-Diagnose.
- `tempo` (14–15), `simulation_laeuft` (13): Simulationsmetadaten.

#### Zählerbedeutung Kühlhaus

- `kumulierte_energie` und `laufzeit` zählen seit dem Start des Kühlhausprozesses. Ein Neustart des Prozesses setzt sie auf 0; ein Neustart im Master oder ein neuer Master-Prozess lässt sie weiterlaufen.
- **Energie eines Laufs:** Innerhalb eines Laufs (`masterSession` + `runId`) erkennt man einen Abschnitt am sinkenden Zählerstand. Je Abschnitt zählt der letzte minus der erste gültige Stand; die Summe der Abschnitte ist die belegte Energie des Laufs. Energie vor dem ersten gespeicherten Punkt eines Abschnitts fehlt; die Abdeckung gilt dann als möglicherweise unvollständig.
- **Einschränkung:** Das Kühlhaus hat keine eigene Prozesskennung wie die PV (`pvSessionId`). Ein Neustart wird nur am sinkenden Zählerstand erkannt. Liegt der neue Stand beim ersten gespeicherten Punkt schon über dem alten, bleibt der Neustart unerkannt. Reicht das nicht, bekommt das Kühlhaus eine eigene Prozesskennung im Registerplan.
- Bei `uncertain/stale` oder `bad/masterLost` steht der Zähler. Ein solcher Stand ist kein bestätigter Endstand (siehe Gerätequalität).

#### InfluxDB-Abbildung Kühlhaus

Umgesetzt in `DeviceMessageMapper` und `KuehlhausFieldMap` ([TelemetryPersistence](../../src/TelemetryPersistence/README.md#gerätetelemetrie-lb05-phase-3)). Datenweg im gemeinsamen Probelauf bis zum Testbucket geprüft.

| Element | Festlegung | Begründung |
|---|---|---|
| Bucket | Vorgesehen `Live-Sim-Data` ohne Löschfrist; bis zur Freigabe des Produktivbuckets ein separater Testbucket | Läufe sollen dauerhaft abfragbar bleiben. Eine Aufbewahrungsfrist misst InfluxDB an der realen Uhr, nicht an der Modellzeit |
| Measurement | `cold_room` | Je Gerätetyp ein Measurement; zusammengehörige Werte eines Gerätestands stehen in einem Punkt |
| Tags | `device_id`, `master_session` (GUID ohne Bindestriche), `run_id` | Wenige, stabile Werte, nach denen gefiltert wird. Sitzung und Lauf trennen wiederholte Läufe über denselben virtuellen Zeitraum |
| Fields | Feldliste oben; Float für Leistung, Energie, Temperaturen und Laufzeit; Integer für Tür, Kompressor und Codes; dazu `seq` (Integer), `message_id`, `quality`, `quality_reason` (Text) | Messwerte ändern sich mit jedem Punkt. `seq`, `message_id` und Qualität wären als Tag bei jeder Nachricht eine neue Reihe |
| Einheiten | fest im Schema (Tabelle oben), nicht im Punkt; der Mapper lehnt Nachrichten mit abweichender Einheit ab | Eine Einheit je Feld; eine stille Umstellung würde alte und neue Werte vermischen |
| Zeitstempel | `simTimeEpoch` der Nachricht, also die Modellzeit des gelesenen Gerätestands, als UTC; Auflösung ganze Sekunden, geschrieben mit Präzision Nanosekunden | Die Abfrage läuft über die virtuelle Zeit. Die reale Abfragezeit `polledAtUtc` wird nicht gespeichert |
| Wiederempfang | gleiche Identität (Measurement + Tags + Zeitstempel), InfluxDB überschreibt idempotent | Wiederzustellung und Worker-Neustart erzeugen keinen zweiten Punkt |
| Wiederholte Läufe | `master_session` + `run_id` trennen Läufe | Ein neuer Lauf oder Master-Prozess schreibt in eine eigene Reihe, auch bei gleichem virtuellen Zeitraum |

**Arbeitsteilung (abgestimmt, Frage 24):** Alexanders erste Etappe definiert und prüft fachliche Messwerte nur für PV und Wetter. Der gemeinsame Nachrichtenrahmen und der Persistenzdienst sollen zusätzliche gerätespezifische Zuordnungen aufnehmen können, ohne ungeprüft sämtliche Register zu speichern. Die verantwortlichen Teammitglieder wählen und begründen die Messwerte für Batterie, DC-Ladesäule und Kühlhaus separat. Die LB05-Teamabnahme bleibt offen, bis alle vier Pflichtgeräte nachweislich in InfluxDB ankommen; Wetter ersetzt kein Pflichtgerät.

## Offene Entwurfsfragen

- **Punkt- und Ereignisidentität (PV/Wetter umgesetzt):** Messpunkte nach Quelle, Lauf und virtueller Zeit trennen. Ereignisse verwenden dieselbe virtuelle Zeit und ein zusätzliches stabiles `event_id`-Tag; die [Worker-Dokumentation](../../src/TelemetryPersistence/README.md#änderungsereignisse-für-pv-und-wetter) beschreibt den Wiederanlauf. Beim Wetter haben `simTimeUtc` (Zeit der Veröffentlichung im Modell) und `modelTimeUtc` (Stundenbeginn des Wetterwerts) unterschiedliche Bedeutung und dürfen nicht verwechselt werden.
- **Speicherschema und Betrieb:** Measurements, Tags, Fields, UTC-Schreibpräzision, genaue Nachrichtenbestätigung und Nachweise ergänzen. Für das Downsampling sind Ziel-Bucket, Auslöser, Aggregationsfenster, Aggregate und der Umgang mit verspäteten Messpunkten offen. Log-Ablage, Aufbewahrungsgrenze und Zusammenfassung von Wiederholungen konkretisieren.

## Umsetzung und Abnahme

1. **Gemeinsamen Vertrag umsetzen.** Die am 2026-12-13 abgestimmte Registererweiterung, die Bindung der Master-Sitzung an den Modellstand und die Regeln für Altgeräte umsetzen. Bestehende Registeradressen und der Viewer-Pfad bleiben erhalten. Im Test einen Master-Prozesswechsel bei gleicher Laufnummer prüfen.
2. **Persistenz und Pflichtnachweise zuerst.** Eigenständigen Worker, Bucket und automatische Verdichtung mit PV, Wetter und den übrigen Pflichtgeräten umsetzen. Abnahme: alle vier Pflichtgeräte abfragen; eine echte Nachricht bis zum InfluxDB-Punkt verfolgen; denselben Punkt nach Containerneustart mit unverändertem Volume abfragen; DB-Ausfall, fehlende Quittung nach erfolgreichem Schreiben und Wiederverbindung prüfen. Zusätzlich PV-Prozesswechsel, beobachtete Änderungen in der Pause und Aggregation ohne doppelte Energie prüfen.
3. **Leitstand, Swagger und Export ergänzen.** Fehler und Wiederanlauf in der Fehlerdiagnose aus demselben Betriebslog anzeigen. Für dieselbe PV und denselben Zeitraum Werte und Lücken in gespeicherter Abfrage, UI und API vergleichen. Beim Export sicherstellen, dass ein vollständiger Lauf alle verfügbaren Punkte und Ereignisse enthält, aber keine Daten eines zweiten Laufs mit identischer Modellzeit. Swagger lokal ohne CDN prüfen.

Architekturentscheidung und verworfene Alternativen: [ADR-0016](../planing/ADR-Alexander.md#adr-0016).
