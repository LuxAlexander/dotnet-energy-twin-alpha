# LB05 – Vorschläge für die Teamabstimmung

**Status:** Die Fragen 22–24 hat das Team am 2026-12-13 wie vorgeschlagen angenommen. Die Entscheidungen und die Registerbelegung stehen im [Zeitreihenvertrag](../contracts/Zeitreihenvertrag-LB05.md#teamentscheidungen-vom-2026-12-13). Die Arbeitsteilung weiter unten bleibt ein Vorschlag. Fachliche Entscheidungen für PV und Wetter stehen im [LB05-Zeitreihenvertrag](../contracts/Zeitreihenvertrag-LB05.md); Begründung und Alternativen in [ADR-0016](ADR-Alexander.md#adr-0016).

## Drei Fragen an das Team

| Frage | Vorschlag | Woran erkennen wir, dass es funktioniert? |
|---|---|---|
| **22. Laufwechsel:** Lassen wir eine Messung aus, wenn ihr Lauf nicht eindeutig feststeht? | Ja. Die beim Rechnen gültige `masterSession` gehört zusammen mit `runId` und Modellzeit zur konkreten Gerätelesung. Sie nicht aus einem separaten MQTT-Status ableiten. Bei einer uneindeutigen Lesung erneut lesen; bleibt sie uneindeutig, die Messung nicht historisieren und die Lücke sichtbar machen. Belegung der Register und Konsistenzprüfung gemeinsam festlegen. | Master A, Lauf 1 → Master B, Lauf 1, während das Gateway weiterliest: kein Wert aus A landet in B. |
| **23. Kompatibilität:** Dürfen alte und neue Geräte zunächst parallel laufen und die neuen Metadaten später Standard werden? | Ja. Bestehende Modbus-Adressen `0–49`, MQTT-Topics und LB03-Pflichtfelder unverändert lassen. `masterSession` und stabile Nachrichtenkennung zunächst optional zu `schemaVersion: 1` ergänzen. Altgeräte bleiben im Viewer sichtbar; ohne eindeutige Laufkennung keine LB05-Historisierung. Später können die Metadaten mit einer neuen Vertragsversion zu Pflichtfeldern werden, sobald Gateway, Viewer und weitere Empfänger migriert sind. | Alt- und Neugerät bleiben sichtbar; nur eindeutig zugeordnete Messdaten landen in InfluxDB. Eine Wiederauslieferung erzeugt keinen zweiten Punkt. |
| **24. Messwertauswahl:** Entscheidet jedes Teilteam über die Werte seiner Geräte, während wir den Nachrichtenrahmen gemeinsam festlegen? | Ja. Gemeinsam sind Gerätekennung, virtuelle Messzeit, Lauf, Sequenz und Qualität. Alexander definiert PV und Wetter. Batterie, DC-Ladesäule und Kühlhaus erhalten eigene Feldzuordnungen und fachliche Begründungen durch die jeweiligen Verantwortlichen. Keine automatische Speicherung sämtlicher Register. Wetter ist ein Zusatz und ersetzt kein Pflichtgerät. | Jede Quelle hat eine nachvollziehbare Feldliste mit Einheiten und Zählerbedeutung; vor der Teamabgabe kommen alle vier Pflichtgeräte nachweislich in InfluxDB an. |

## Vorgeschlagene Arbeitsteilung

- **Alexander:** PV- und Wetter-Zuordnung, PV-Laufenergie und PV-Prozessabschnitte; Wetter als erster durchgängiger Testpfad. Die vorhandenen Wetter-MQTT-Nachrichten enthalten bereits `masterSession` und `runId`.
- **Susanne:** Abstimmung für Zeit, gemeinsame Register und Gateway sowie fachliche Feldliste der DC-Ladesäule. **Dominik:** fachliche Feldlisten für Batterie und Kühlhaus. Die Zuordnung folgt den [bisherigen Projektzuständigkeiten](../../README.md#zuständigkeiten); konkrete LB05-Aufträge sind nicht zugesagt.
- **Gemeinsamer Persistenzdienst:** Federführung und Grenzen im Team absprechen. Vorgeschlagene Implementierungspakete stehen unten; MQTT-Empfang, Validierung, InfluxDB-Schreiben und fachliche Zuordnungen bleiben getrennt.
- **Abgrenzung:** Jeder kann an der gemeinsamen Modbus-/Gateway-Schnittstelle mitarbeiten; verbindliche gemeinsame Änderungen vorher im Team abstimmen. Quellcode und gerätespezifische Feldzuordnungen von Batterie, DC-Ladesäule und Kühlhaus bleiben bei den jeweiligen Verantwortlichen. Nur gemeinsam nutzbare Infrastruktur vorbereiten, keine fremden Simulatoren stellvertretend umbauen.

## Unabhängig startbare erste Etappe

1. Das startbare .NET-10-Worker-Gerüst mit vorhandenem MQTTnet und einem klaren Übergabevertrag an die Speicherkomponente aufsetzen. Der Worker validiert und ordnet Nachrichten zu; die Speicherkomponente erhält bereits zugeordnete Messpunkte, keine MQTT-Nachrichten. Feldzuordnungen ausdrücklich je Quelle registrieren und erst nach gemeldetem Schreiberfolg quittieren.
2. Einen schlanken InfluxDB-HTTP-Schreibadapter als gemeinsame Ausgangsbasis für Dominik bauen, nicht als wegwerfbare Demo oder zweite Implementierung. URL, Organisation, Bucket und Token sind konfigurierbar; keine Zugangsdaten einchecken. Der Adapter schreibt einen vorbereiteten Punkt mit unveränderter virtueller Zeit und gibt Schreiberfolg oder Fehler zurück. Wetterfelder und Broker-Logik bleiben außerhalb des Adapters. Anfänglich nur einen isolierten Testbucket verwenden und einen echten Wetter-MQTT-Punkt anhand von Standort, Lauf, virtueller Zeit und Wert zurücklesen. Der Wetterpfad benötigt noch keine Modbus-Erweiterung und ersetzt keinen Pflichtnachweis.
3. PV-Zählerlogik und PV-Zuordnung im eigenen Bereich vorbereiten. Bestehende Register, gemeinsame MQTT-Felder, die anderen Simulatoren und den laufenden Docker-Aufbau nicht ändern. Die PV-Historisierung bleibt bis zur freigegebenen Laufkennung unvollständig; keine ersatzweise aus Wanduhr oder Master-Status berechnete Laufkennung verwenden.

**Ergebnis Wetterpilot:** Worker und Minimaladapter sind in [`src/TelemetryPersistence`](../../src/TelemetryPersistence/README.md) vorhanden. Der [isolierte Wetter-Nachweis](../verification/lb05-weather-pilot/README.md) belegt Schreiben und Rücklesen eines echten Wetterpunkts. Das produktive Schema und Wiederholungslogik bleiben beim Ausbaupaket.

**Nach Teamfreigabe:** Gemeinsame Schnittstelle implementieren, PV über den bestehenden Modbus–Gateway–RabbitMQ-Pfad anschließen und die übrigen Zuordnungen ergänzen. Erst danach den Pflichtnachweis für alle vier Geräte beanspruchen. Der vollständige Ablauf mit Verdichtung, Leitstand, Swagger und Export steht im [Abnahmeplan](../contracts/Zeitreihenvertrag-LB05.md#umsetzung-und-abnahme).

## Vorschlag für die Aufteilung der Pflichtimplementierung

Verglichen wird **nur noch zu implementierende LB05-Pflichtfunktionalität**. Gesamtlauf, Neustart- und Fehlernachweise, Abfragen, SRS, Abgabedokumentation und Abgabe bleiben erforderlich, zählen aber nicht zum Vergleich. Wetterhistorie, zusätzliche Verdichtung, Leitstand-Historie, Swagger und Export zählen ebenfalls nicht. Bereits vorhandene Infrastruktur und Demo werden nicht als offene Arbeit gewertet. Implementierter Wiederanlauf und Fehlerbehandlung zählen dagegen, weil sie Teil der Anwendung sind; der Probelauf und seine Dokumentation zählen nicht.

| Vorgeschlagenes Paket | Eigener Implementierungsumfang |
|---|---|
| **Alexander: Worker-Eingang und PV** | Startbares Worker-Gerüst, MQTT-Empfang und Validierung, Verbindung der Quittierung mit dem bestätigten Schreibergebnis, Registrierung der Quellzuordnungen; minimaler erweiterbarer InfluxDB-HTTP-Adapter als Ausgangsbasis; PV-Laufenergie, PV-Prozessabschnitte und PV-Feldzuordnung. Gemeinsamen Übergabevertrag mitgestalten, keine fremden Simulatoren bearbeiten. |
| **Susanne: Gerätezeit und Gateway** | Laufkennung an den Gerätestand binden, gemeinsame Modbus-Erweiterung mit Konsistenzprüfung und Altgerätepfad, Transport ins MQTT-Schema mit stabiler Nachrichtenkennung; DC-Ladesäule und ihre Feldzuordnung. |
| **Dominik: InfluxDB und weitere Geräte** | Den vorhandenen Minimaladapter für das vereinbarte Produktionsschema ausbauen: Messpunktidentität, Datentypen, idempotentes Schreiben und Behandlung vorübergehender Schreibfehler; Batteriespeicher und Kühlhaus samt Feldzuordnungen. |

**Ziel für die Abstimmung:** drei vergleichbare Codepakete. Als Vorschlag soll jedes der beiden anderen Pakete im geschätzten Implementierungsaufwand höchstens 10 % unter Alexanders Paket liegen. Die Tabelle ist eine Schnittaufteilung, keine belastbare Schätzung oder Zusage der Teammitglieder. Jedes Paket separat durch die Verantwortlichen schätzen und gegebenenfalls technisch neu zuschneiden, statt Doku oder Abnahme als Ausgleich heranzuziehen.
