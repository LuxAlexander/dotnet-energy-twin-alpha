# EnergyTwin.Web – lokale Bedienoberfläche

**Stand:** 2026-12-01. Blazor Interactive Server mit Vorführ-Startseite, Simulatorseiten mit Live-Diagrammen, Fehlerdiagnose, Instanzverwaltung und bestätigter Bedienung.

## Start

.NET 10 SDK, aus dem Repository-Root:

```text
dotnet run --project src/EnergyTwin.Web
```

[Lokale Oberfläche](http://localhost:5180). Loopback-Zugriff unter Windows und Linux vorgesehen;
kein automatischer Browser-, Broker- oder Simulatorstart. Port über `--Web:Port=5181`
oder `Web__Port` (1024–65535). Alle Browserdateien werden lokal ausgeliefert.

Unter „Darstellung“ lassen sich System, Hell und Dunkel wählen. Farbfelder und ein Farbwähler setzen die Akzentfarbe;
der zweite Farbwähler tönt Hintergrund, Seitenleiste und Karten unabhängig davon. Modus und beide Farben werden
im Browser gespeichert. Status- und Diagrammfarben behalten ihre Bedeutung.
Unter „Module und Geräte“ lässt sich jede Kategorie einzeln ein- und ausklappen.

## Anlagenübersicht und Fehlerdiagnose

Der Leitstand bündelt die virtuelle Uhr mit Master-Steuerung, Dienststatus, Anlagenbilanz und aktuelle Störungen.
Die vier Karten für PV, Batterie, Ladesäule und Kühlhaus
zeigen den Betriebsstatus; „Instanz auswählen“ öffnet bei mehreren Geräten die Liste. Einzelmesswerte und
Geräteverläufe stehen auf den Simulatorseiten. Einzelne Instanzen werden in ihren Einstellungen gestartet.

Die Anlagenbilanz summiert die Wirkleistung in kW: PV, Lade- und Kühlverbrauch sowie Speicherleistung (positiv
beim Laden, negativ beim Entladen). Positiver Gesamtsaldo bedeutet rechnerischen Netzbezug, negativer Überschuss;
der Saldo ist kein Messwert am Netzanschluss. Berücksichtigt werden aktuelle, gültige Gateway-Messwerte des
bestätigten Master-Laufs. Fehlt bei erkannten aktiven bzw. erreichbaren Feldgeräten ein verwendbarer Messwert,
zeigt die Bilanz „Unvollständig“ und keinen Gesamtsaldo.
Das Energieflussbild zeigt Netz, PV, Speicher, Ladesäulen und Kühlhäuser an einer schematischen Sammelschiene.
Pfeile zeigen die Richtung und Linienbreiten die relativen Leistungen; fehlende Werte werden nicht als null dargestellt.
Ein Klick auf einen Knoten zeigt den aktuellen Wert und gegebenenfalls den Link zur Instanzauswahl.
Auf schmalen Bildschirmen wird das Schaubild zur Liste. Der Netzleistungsverlauf darunter zeigt bis zu 360 Stichproben auf der virtuellen Zeitachse: Bezug oberhalb,
Einspeisung unterhalb der Nulllinie. Unvollständige Bilanzen bleiben Lücken. Ein Wechsel des Master-Laufs
oder ein Neustart des Webdienstes setzt den Verlauf zurück; er wird nicht in InfluxDB gespeichert.

„Fehlerdiagnose“ zeigt erkannte Gerätestörungen, Verbindungsprobleme und fehlgeschlagene Starts mit einem
Link zur betroffenen Instanz. Gesunde und regulär gestoppte Geräte erscheinen dort nicht. Gespeicherte
Startfehlermeldungen lassen sich ausblenden und verschwinden nach einem erfolgreichen Start automatisch.

## Live-Empfang

„MQTT-Nachrichten“ gruppiert den Empfang nach Geräten, Gateway, Wetter und weiteren Quellen.
Unter „Geräte“ führt der Gerätetyp direkt zur Karte der Instanz. Beim Wetter führt der Standort zur Karte.
Der Statuspunkt neben dem Titel zeigt die Verbindung: Grün = verbunden, Gelb = Broker startet,
Rot = Fehler, Grau = Broker läuft nicht. Live-Kennzahlen und Register stehen auch auf der Simulatorseite.
Die Kopfzeile zeigt die Zustände für Master, MQTT, Gateway und den lokalen InfluxDB-Port auf allen Seiten.
Für Gerätedaten das Gateway starten, für Wetterdaten den Wetterdienst. Der Start über die Web-App aktiviert Wetter-MQTT.
Die Anzeige enthält Messwerte mit Einheit, virtuelle Zeit, Lauf, Sequenz, Qualität,
reale Empfangszeit sowie die empfangene JSON-Nachricht zur Diagnose.
Neue Gerätekennungen erscheinen automatisch. Anzeigenamen und Topics sind durchsuchbar; unveränderte Topics
und JSON-Nutzlasten stehen unter „Technische Details“. Pastellfarbene Karten kennzeichnen die Messwerte, etwa Leistung
in Gelb, Energie in Grün, Temperatur in Pfirsich und elektrische Größen in Blau.
Prozessstatus und globale Master-Zeit werden nicht aus einzelnen Geräten abgeleitet.

Verbindung: `Mqtt:Host` (Standard `127.0.0.1`), `Mqtt:Port` (1883), optional `Mqtt:EnvFile`.
Beispiel: `dotnet run --project src/EnergyTwin.Web -- --Mqtt:Port=1884`.
Zugangsdaten kommen aus `ENERGYTWIN_MQTT_USER` und `ENERGYTWIN_MQTT_PASSWORD`, ersatzweise
`docker/.env` im gefundenen Repository-Root. Bei veröffentlichten Dateien außerhalb des Repositories
den Dateipfad ausdrücklich setzen oder Umgebungsvariablen verwenden. Keine Passwörter in appsettings.

MQTTnet empfängt `energytwin/#` mit QoS 1; die fünf Wettertopics, der Wetterstatus sowie
`energytwin/gateway/<ID>/status`, Master-Status und -Antworten sowie je Gerät
`energytwin/devices/<ID>/status` zusätzlich exakt,
damit RabbitMQ gespeicherte Nachrichten sofort liefert. Ohne diese exakten Abos erscheint ein
retained Gateway-Status bei einem Wildcard-Abo erst mit der nächsten Wiederholung (standardmäßig
30 Sekunden). MQTT-Empfang und letzte Nachrichten liegen
browserunabhängig im Singleton; Neuladen verliert sie nicht. Ein Webdienst-Neustart leert sie.
Maximal 512 Topics und 256 KiB Text pro Nachricht werden angenommen, keine dauerhafte Speicherung.
Ungültige JSON-/Schema-Nachrichten werden gezählt und verworfen, leere Nachrichten löschen das Topic.

Verbindungsfehler führen zu Neuversuchen mit 1–30 Sekunden Abstand. Nach Verbindungsverlust sind alle
letzten Werte unbestätigt; auch nach Reconnect bleiben sie das bis zum erneuten Empfang.
Gerätemesswerte werden nach 15 realen Sekunden, Status nach 45 Sekunden als veraltet gekennzeichnet.
Bei abweichenden Publisher-Intervallen können diese konservativen Grenzen zu Warnungen führen.
Qualität und Offline-/Dekodierstatus bleiben sichtbar. Wetterwerte werden mit Source-/Master-Sitzung
und Lauf des Dienststatus abgeglichen. Gespeicherte Pausenstände sind keine Prozess-Lebendbestätigung.
PV-Befehle verwenden den lokalen Steuerzugang. Master-Befehle werden wie unten beschrieben gesendet. Befehle werden nicht für spätere Neuversuche gepuffert.

## PV-Historie und Export (LB05-Pilot)

Unterhalb des Live-Diagramms auf der PV-Seite **Historie → Gespeicherte Läufe laden** wählen. Dann PV-Instanz und optional das virtuelle UTC-Zeitfenster auswählen und **Messpunkte anzeigen**. Negative Wirkleistung bedeutet Einspeisung. Der belegte Zählerzuwachs ist die Summe gültiger Zählerdifferenzen innerhalb desselben PV-Prozesses, keine Garantie für den vollständigen Ertrag. Fehlende Werte erscheinen als „—“. Bei mehr als 2.000 Punkten das Zeitfenster eingrenzen oder die vollständige Auswahl herunterladen.

Standardziel ist `Live-Sim-Data` mit separatem Lesetoken aus der [einmaligen Einrichtung](../../docker/README.md#live-telemetrie-einrichten-lb05). Für isolierte Tests können Bucket, Organisation und Lesetoken überschrieben werden. Aus dem Repository-Hauptordner in PowerShell 7:

```powershell
$env:ENERGYTWIN_PV_HISTORY_TOKEN = Read-Host -MaskInput 'InfluxDB-Lesetoken'
dotnet run --project src/EnergyTwin.Web -- --PvHistory:Organization <organisation> --PvHistory:Bucket <testbucket>
Remove-Item Env:ENERGYTWIN_PV_HISTORY_TOKEN
```

`PvHistory:Url` ist standardmäßig `http://127.0.0.1:8086` und erlaubt nur Loopback. Das Token bleibt serverseitig.

Der Download nutzt `GET /api/v1/simulations/{simulationId}/pv/export`. Die Laufkennung ist `<Master-UUID ohne Bindestriche>:<Laufnummer>`; optional sind `deviceId`, `from` (inklusiv) und `to` (exklusiv), jeweils in virtueller UTC-Zeit mit `Z`. Ohne diese Filter liefert die API alle gespeicherten PV-Messpunkte und Änderungsereignisse des Laufs. Eine Messpunktzeile enthält u. a. `deviceId`, `pvSessionId`, `simTimeUtc`, `messageId` und `values` (Messwerte unter ihren MQTT-Schlüsseln; fehlende Werte sind `null`). Kein Treffer ergibt einen leeren Download. [Isolierte Probe](../../docs/verification/lb05-weather-pilot/README.md#pv-historie-und-export-im-leitstand).

### Änderungsereignisse im NDJSON

PV- und Wetterexport streamen erst die Messpunkte im bisherigen Format, anschließend Ereigniszeilen mit `kind: "change"`, `eventId`, `simTimeUtc`, der Quell- und Laufkennung und `changes` (je Feld `oldValue` und `newValue`). Dieselben Quell- und Zeitfilter gelten für beide Arten von Zeilen. Diagramme und JSON-Gerätehistorie lesen weiterhin nur Messpunkte. Für einen vollständigen Lauf den Export nach Ende der Aufzeichnung starten; ein laufender Export ist kein transaktionaler Snapshot.

## Gerätehistorie als JSON und Swagger (LB05)

Die [lokale Swagger UI](http://localhost:5180/swagger/) verwendet dieselbe Konfiguration wie PV-Historie und Wetterexport. Das OpenAPI-Dokument liegt unter `/swagger/v1/swagger.json`; die Oberfläche benötigt kein CDN.

1. `GET /api/v1/simulations` liefert die gespeicherten Laufkennungen (`simulationId`), Geräte-IDs (`deviceId`) und Measurements.
2. `GET /api/v1/simulations/{simulationId}/{measurement}?deviceId=…` liefert die zugehörigen Messpunkte als JSON. Die vier konkreten Routen enden auf `pv`, `charger`, `battery` und `cold_room`.

Die Punkte sind nach Modellzeit aufsteigend sortiert. Optional grenzen `fromUtc` (inklusiv) und `toUtc` (exklusiv) den Zeitraum ein: ISO 8601 in UTC mit `Z`. `limit` erlaubt 1–1.000 Punkte, Standard 200. Unbekannte Läufe und Geräte ergeben `[]`, ungültige Filter `400`, fehlende Lesekonfiguration `503` und ein InfluxDB-Abfragefehler `502`. Die Antwort enthält Nachrichtenkennung, Qualität und Messwerte unter ihren MQTT-Schlüsseln; fehlende Werte sind `null`. Einheiten stehen im [Zeitreihenvertrag](../../docs/contracts/Zeitreihenvertrag-LB05.md). Es gibt keine Schreib- oder Steuerendpunkte in dieser API; die bisherigen NDJSON-Exporte bleiben unverändert.

## Wetterexport (LB05-Pilot)

Der Leitstand kann gespeicherte Wetterpunkte und Änderungsereignisse eines Simulationslaufs als NDJSON herunterladen. Standardmäßig nutzt er dieselbe Live-Einrichtung und dasselbe Lesetoken wie die PV-Historie. Für einen isolierten Probelauf den Leitstand aus dem Repository-Hauptordner in PowerShell 7 starten:

```powershell
$env:ENERGYTWIN_WEATHER_EXPORT_TOKEN = Read-Host -MaskInput 'InfluxDB-Lesetoken'
dotnet run --project src/EnergyTwin.Web -- --WeatherExport:Organization <organisation> --WeatherExport:Bucket <testbucket>
Remove-Item Env:ENERGYTWIN_WEATHER_EXPORT_TOKEN
```

`WeatherExport:Url` ist standardmäßig `http://127.0.0.1:8086` und erlaubt nur Loopback. Das Schreibtoken erhält ausschließlich der Worker. Das Lesetoken bleibt serverseitig.

Mit derselben Konfiguration stehen zwei lesende Wetter-Endpunkte in [Swagger](http://localhost:5180/swagger/) bereit:

- `GET /api/v1/simulations/weather` findet gespeicherte Laufkennungen und Standorte.
- `GET /api/v1/simulations/{simulationId}/weather?location=salzburg` liefert nach Modellzeit aufsteigende Wetterpunkte als JSON. Optional: `fromUtc` (inklusiv), `toUtc` (exklusiv) und `limit` (1–1.000, Standard 200). Unbekannte Kombinationen ergeben `[]`, ungültige Filter `400`, fehlende Lesekonfiguration `503` und Abfragefehler `502`. Änderungsereignisse stehen weiter im NDJSON-Export; eine eigene Wetterseite gibt es nicht.

`GET /api/v1/simulations/{simulationId}/weather/export` nutzt als `simulationId` die Master-Sitzung aus der Wetter-MQTT-Nachricht als UUID ohne Bindestriche und die positive Laufnummer, getrennt durch einen Doppelpunkt: `<masterSession:N>:<runId>`. Ohne Parameter werden alle gespeicherten Wetterpunkte und Änderungsereignisse dieses Laufs ausgegeben. Optionale Filter:

| Parameter | Bedeutung |
|---|---|
| `location` | Standortkennung, z. B. `salzburg` |
| `from` | Inklusive Untergrenze der virtuellen Veröffentlichungszeit, z. B. `2020-03-20T12:00:00Z` |
| `to` | Exklusive Obergrenze derselben Zeit; bis zu neun Nachkommastellen zulässig |

Zeilen enthalten u. a. `simTimeUtc` (Zeit der Veröffentlichung im Modell), `modelTimeUtc` (Beginn der Wetter-Modellstunde), `temperatureC` (°C), `irradiationWm2` (W/m²), `mode`, `condition` und `messageId`. Kein Treffer ergibt `200` mit leerer Datei; ungültige Filter `400`, fehlende Konfiguration `503`, ein Lesefehler vor Ausgabebeginn `502` bzw. `504` bei Zeitüberschreitung. Ein unterbrochener Download gilt nicht als vollständig; das Zeitlimit beträgt zwei Minuten. Separate Änderungsereignisse, PV-Export und Swagger gehören nicht zu diesem Pilot.

[Reproduzierbarer Integrationsnachweis](../../docs/verification/lb05-weather-pilot/README.md#wetterexport-im-leitstand)

## Live-Verläufe und gerätespezifische Live-Ansichten

Die Ansichten unter `/module/{Id}` zeigen Live-Kennzahlen, dekodierte Register unter „Register“ und je Gerät
einen passenden Verlauf: PV-Wirkleistung, Lade- und Entladeleistung der Batterie, Leistung je Ladepunkt
oder Ist- und Solltemperatur beim Kühlhaus. Ohne passende Nachrichten zeigen die vier Geräteseiten einen
Leerzustand statt Beispielwerten. Wetter zeigt alle fünf Standorte; Gateway zeigt seine Statusnachricht.

Das Diagramm nutzt die tatsächlichen Abstände auf der virtuellen Zeitachse. Zeitfenster: gesamter verfügbarer
Verlauf, letzte Stunde, letzte 6 oder 24 Stunden, jeweils bezogen auf den jüngsten gespeicherten Messzeitpunkt.
Maus-Tooltip, Tastaturregler und Tabelle zeigen Werte je Zeitstempel. Fehlende Werte werden als Lücken
dargestellt und nicht als Null eingetragen.

Der begrenzte Verlaufsspeicher `Live/LiveTrends.cs` hält je Messwert-Schlüssel bis zu 720 Punkte im Webdienst
(browserunabhängig, konfigurierbar über `Live:History:MaxPoints`), ohne dauerhafte Speicherung. Nur ein Neustart
des Webdienstes leert den gesamten Speicher; beim Wechsel der Laufkennung beginnt die gezeigte Kurve neu.

## Short Info und Moduldetails

`/short-info` zeigt die konfigurierten Instanzen als filterbare Karten mit jeweils einem aktuellen Kurzinfo-Wert.
Bei fehlenden, veralteten oder ungültigen Messdaten zeigt die Karte „Keine aktuellen Live-Daten“. Der bisherige
Pfad `/vorschau` öffnet dieselbe Seite. Auf den Simulatorseiten sind Live-Übersicht, Bedienung, Einstellungen
und Register getrennt. Wetter und Infrastruktur haben eigene Darstellungen.
Der PreviewCatalog ist kein Laufzeitspeicher und dient als Beispielfallback.

## Instanzverwaltung und Prozessverwaltung

Instanzen sind in `instances.local.json` im Projektordner lokal gespeichert (nicht versioniert; Pfad über
`Instances:File`). Über `/instanz/neu` Geräteinstanzen (PV, Batterie, Ladesäule, Kühlhaus) anlegen;
Kennung und Modbus-Port werden vorgeschlagen, Kennungs- und Portkonflikte werden abgelehnt, speichern
allein startet keinen Prozess. Bei aktuellen Live-Daten steht ein farblich hervorgehobener Kurzinfo-Wert auf der Karte.
Bei einem belegten Geräteport bleibt der Start gesperrt. Bei getrenntem oder verspätet gestartetem Broker
verbinden sich Web-App und Master automatisch erneut.

Im Reiter „Einstellungen" einer Instanz: Starten, Beenden und Löschen
(allein für Geräteinstanzen). Unter „MQTT-Nachrichten“ lassen sich RabbitMQ („Kommunikation“) und
InfluxDB („Datenbank“) separat starten.
„Alles starten" startet RabbitMQ und InfluxDB über Docker Compose, wartet auf ihre Healthchecks und startet danach die Telemetriespeicherung. Nach diesem Startschritt (dessen Ergebnis im Leitstand angezeigt wird) startet es den Time Master
(zunächst pausiert), dann Gateway, Wetterdienst und Geräte in dieser Reihenfolge. Sobald die Steuerung
bereit ist, sendet „Alles starten" innerhalb der Wartezeit den Fortsetzen-Befehl. Läuft die Wartezeit
ab, kann der Master nach dem Verbindungsaufbau manuell fortgesetzt werden. Ist ein Port belegt oder läuft
unser Master bereits extern, wird das Modul übersprungen (Meldung pro Modul). Der Startbereich zeigt den Fortschritt
und weist nur bei einem laufenden Geräte-Image-Build auf Internetbedarf hin. Kurzmeldungen verschwinden nach zwei Minuten.
„Alles starten" ist deaktiviert, sobald alle Module laufen; „Alles stoppen" stoppt nach Bestätigung Master → Geräte
→ Wetter → Gateway → Telemetriespeicherung → RabbitMQ und InfluxDB, ohne Docker-Datenvolumes zu löschen.

Grenzen: Nach einem Webdienst-Neustart laufen Prozesse weiter und werden an Port und Kommandozeile
wiedererkannt; sie können dann über „Einstellungen → Beenden" bzw. „Alles stoppen"
geordnet beendet werden. Programme fremder Anbieter auf belegten Ports werden geschützt und nicht
berührt. „Alles starten" startet keine Module doppelt: belegt ein Port oder läuft unser Master
bereits extern, wird das Modul übersprungen (Meldung pro Modul). Ein laufendes Gateway wird dagegen
mit der aktuellen Geräteliste neu gestartet, damit neue Anlagen Live-Daten liefern. Sichere Wiedererkennung nach
Neustart bleibt auf Port+Kommandozeile beschränkt. Der verwaltete Master startet mit `--mqtt`; Pause/Fortsetzen ist bei frischem Master-Status verfügbar.
Tempoänderung und neuer Lauf stehen auf der Masterseite bereit. Prozessprotokolle liegen unter
`%TEMP%\energytwin-web\<Kennung>.log`. Der Startknopf unter „RabbitMQ → Einstellungen“ verwendet Docker Compose.
Beim Starten, Beenden oder Löschen einer Geräteinstanz wird ein
laufendes Gateway mit der aktuellen Geräteliste neu gestartet, damit neue Anlagen ohne manuellen Neustart
Live-Daten liefern.

## Geräte bearbeiten

Unterscheiden sich gespeicherte Startwerte von denen des identifizierten laufenden Geräts, zeigt die
Geräteseite die jeweiligen Werte nebeneinander. „Jetzt neu starten“ übernimmt die gespeicherten Werte
nach Bestätigung. Falls der Neustart nach dem Beenden fehlschlägt, kann die vorige Konfiguration wieder
gestartet werden.

PV-, Kühlhaus- und Ladesäulen-Instanzen legt die Web-App als Linux-Compose-Services im Projekt `energytwin` an.
Docker Desktop zeigt sie in derselben Gruppe wie RabbitMQ und InfluxDB. Jede Instanz erhält einen eigenen Service
und einen lesbaren Namen. Bereits laufende Altcontainer werden weiter erkannt und nicht automatisch neu erstellt.
Der Batteriespeicher bleibt ein lokaler Prozess. Betriebsdetails und Hinweise zur Umstellung stehen in der
[Docker-Anleitung](../../docker/README.md#simulatoren-im-compose-projekt).

Fehlende Images (`energytwin/pv:lb04`, `energytwin/kh:lb04`, `energytwin/dc:lb04`) erstellt sie beim Start automatisch aus dem vollständigen
Repository (höchstens zehn Minuten Buildzeit). Docker Desktop muss mit Linux-Containern laufen; für den
ersten Build ist Internet erforderlich. Vorhandene Images werden weiterverwendet. Beim Neustart erfolgt
die Bereitstellung vor dem Stoppen des laufenden Geräts. Buildfehler stehen in der Rückmeldung und
ausführlich im Webdienst-Protokoll. Die manuellen Image-Builds für
[PV](../../docker/README.md#pv-simulator-im-container-lb04),
[Kühlhaus](../../docker/README.md#kuehlhaus-simulator-im-container-lb04) und
[Ladesäule](../../docker/README.md#ladesaeulen-simulator-im-container-lb04) bleiben möglich. Modbus bleibt auf dem
eingestellten Windows-Port lokal erreichbar, CSV-Dateien bleiben im eingestellten Windows-Ordner.

Unter **Anlagenübersicht → Simulator-Einstellungen → Simulator-Images aktualisieren** baut der Leitstand PV-, Ladesäulen- und Kühlhaus-Images aus dem aktuellen lokalen Repository. Erst nach allen erfolgreichen Builds stoppt und entfernt er die in der Bestätigung genannten verwalteten Container und erstellt sie mit ihren aktiven Startwerten nacheinander neu. Nicht laufende und extern gestartete Geräte bleiben unangetastet. Master, Gateway, Batterie, Wetter, RabbitMQ und InfluxDB laufen weiter. Flüchtige Gerätezustände gehen beim Ersatz verloren; gespeicherte Messdaten und CSV-Dateien bleiben erhalten. Die Ergebnisliste unterscheidet den bestätigten Steuerzugang und einen separat nachgelesenen neuen Messpunkt im Live-Bucket. Bei pausiertem Master kann dieser Messpunkt ausbleiben.
Für die Live-Bedienung aktiviert die Web-App den lokalen Steuerzugang (PV 5191, Kühlhaus 5192, Ladesäule 5193, jeweils nur
Loopback); ein Start gilt erst nach Bestätigung durch diesen Zugang. Die Container werden nach einem
Web-App-Neustart wiedererkannt. Details zu Status und Logs stehen im
[PV-](../../docker/README.md#pv-simulator-im-container-lb04),
[Kühlhaus-](../../docker/README.md#kuehlhaus-simulator-im-container-lb04) und
[Ladesäulen-Abschnitt](../../docker/README.md#ladesaeulen-simulator-im-container-lb04) der Docker-Anleitung.

Bei PV-Anlagen, Batteriespeichern, Ladesäulen und Kühlhäusern erscheinen auch separat gestartete Prozesse desselben Benutzerkontos.
Der Reiter „Einstellungen“ zeigt aktive und gespeicherte Startwerte, die Live-Bedienung und die Kommandozeilenhilfe.
Die Registerwerte stehen im Reiter „Register“. „Speichern“ übernimmt Startwerte für den nächsten Start.
„Speichern und neu starten“ beendet einen erreichbaren Prozess geordnet und startet ihn mit den neuen Werten.
Bei Portkonflikten lässt sich ein freier Port vorschlagen. Nach einem Fehlstart kann der Benutzer den Entwurf
korrigieren oder den Simulator mit den vorherigen Startwerten wieder starten.

Beim Batteriespeicher sind unter anderem Kapazität, Start-SOC und Lade- und Entladegrenzen konfigurierbar.
Im laufenden Betrieb lassen sich die Batterie ein- und ausschalten, Automatik und manueller Betrieb wählen,
Sollleistung und Grenzen setzen sowie simulierte Störungen auslösen und zurücksetzen. Pause und Tempo stehen
im Standalone-Betrieb zur Verfügung. Live-Änderungen gelten für den aktuellen Prozesslauf.

Bei der Ladesäule lässt sich die Gesamtleistung vorgeben. Für beide Ladepunkte stehen Fahrzeugwahl mit
Start- und Ziel-SOC, Anstecken, Laden, Abstecken sowie Kühlungsdefekt und Reset zur Verfügung.
Beim Kühlhaus lässt sich die Solltemperatur einstellen, die Tür bedienen und ein Kompressorausfall
auslösen oder zurücksetzen. Das Bedienen der Tür schaltet das Kühlhaus in den Handbetrieb.

Im Master-Betrieb sind Standalone-Felder ausgeblendet. Bei PV tragen Konsolenintervalle ein Hinweissymbol.
Die Geräte-ID bleibt fest. Modbus bleibt bei Starts aus der Web-App aktiv und über IPv4-Loopback erreichbar.
Bei mehrfach gemeldeter Kennung ist die Bedienung gesperrt.
Details zur [Umsetzung der Gerätebearbeitung](../../docs/Umsetzung-Geraetebearbeitung.md).

### Live-Bedienung auf den Simulatorseiten

Der Reiter „Bedienung“ bietet PV-Reinigung und Störungsstatus, Batteriemodus und Sollleistung, die Bedienung beider
Ladepunkte sowie Solltemperatur und Tür des Kühlhauses. Die Rückmeldung kommt vom Simulator. Die Bedienung
ist auch ohne MQTT-Messwerte verfügbar, sobald ein eindeutiger lokaler Geräteprozess erkannt wird.
Weitere Aktionen und Startwerte stehen im Reiter „Einstellungen“.

## Aufbau und Prüfung

`Live/LiveStore.cs`: threadsicherer letzter Empfangsstand; `Live/MqttReceiver.cs`: Hintergrundempfang;
`Live/LiveTrends.cs`: begrenzter Verlaufsspeicher je Messwert-Schlüssel; `Live/LiveView.cs`: Aufbereitung je Modulart;
`Components/Pages/Live.razor` und `FaultDiagnosis.razor`: Anlagenübersicht und Fehlerdiagnose aus `Live/PlantStatus.cs`;
`Components/Pages/MqttMessages.razor`: MQTT-Nachrichten samt Suche und Nutzlast;
`Components/Pages/Home.razor`: filterbare Kurzinfos mit Live-Kennzahlen aus `Live/OverviewMetrics.cs`;
`Components/Shared/LiveChart.razor`: Verlaufsanzeige mit virtueller Zeit und Wertetabelle;
`Management/InstanceStore.cs`: persistierte Instanzkonfiguration mit Konfliktprüfung;
`Management/ProcessManager.cs`: Start/Stop verwalteter Prozesse, Broker-Start über docker compose,
Wiedererkennung extern gestarteter Prozesse über Port und Kommandozeile sowie Doppelstart-Schutz;
`Management/PvContainers.cs`, `Management/EquipmentContainers.cs` (gemeinsam für `ColdStoreContainers.cs` und `ChargerContainers.cs`), `Management/DeviceContainerRun.cs`:
Image-Build und Containerlauf je Gerät (Labels, Port-Veröffentlichung, lokaler Steuerzugang,
Wiedererkennung nach Web-App-Neustart);
`Components/Pages/AddInstance.razor`: Anlegen von Geräteinstanzen;
`Components/Pages/Module.razor`: Live-Beispiel-Wechsel je Kennung und Instanzaktionen im Einstellungen-Reiter;
`Components/Shared/MasterControls.razor`: Tempo, neuer Lauf und Jahreszeiten-Vorlagen der Masterseite;
`Live/MasterControlClient.cs`: gemeinsamer Master-Zustand und bestätigte Aufträge zwischen Browsern;
`Presentation`, `PreviewCatalog` und `PreviewChart`: Beispielansichten.

Befehlsweg und Duplikatschutz prüfen `tests/SimCore.Tests` (`MasterControlTests`) und
`tests/SimulationMaster.Tests` (`MasterMqttServiceTests`) ohne Broker. Tatsächlich ausgeführte Prüfungen stehen im
[Journal](../../docs/development-journal/alexander-lux.md). Ein Build ersetzt weder Broker-Ausfalltests noch einen
Windows-/Linux-Gesamtprobelauf.

## Master-Steuerung über MQTT

Die Anlagenleiste zeigt echte Master-Zeit (einmal je Sekunde gemeldeter Stand), Modus, Tempo und Lauf.
Pause/Fortsetzen wartet auf eine zuordenbare Master-Bestätigung; diese bestätigt die Annahme inklusive
Wirksamkeitszeitpunkt, nicht vorzeitig den bereits wirksamen Zustand. Die Statusanzeige bleibt empfangsbasiert.
Die Master-Detailansicht zeigt zusätzlich Sitzung und Sequenz. Nach zehn Sekunden ohne gültige Statusmeldung
oder bei Broker-Verlust ist die Bedienung gesperrt. Die Uhr zeigt den letzten Stand mit einem Wartehinweis.
Bleiben Master-Meldungen bei offener Broker-Verbindung aus, baut die Web-App den Empfang neu auf.
Bis zur ersten gültigen Meldung erneuert sie die Master-Abos regelmäßig.
Ein Reconnect allein bestätigt alte Werte nicht. Ein fehlender Bescheid nach sechs Sekunden bedeutet
„Ergebnis unklar“, niemals automatisch Erfolg oder erneutes Senden.
Die Schaltfläche in der Anlagenleiste wechselt zwischen „Pausieren“ und „Fortsetzen“ je nach aktuellem
Master-Modus. Ohne bestätigten Status oder während eines angekündigten Wechsels ist sie gesperrt.

Die Masterseite bietet Tempo (1–100.000, „Übernehmen“) auch im laufenden Betrieb; eine pausierte Simulation
bleibt pausiert. „Neuer Lauf“ übernimmt Datum und Uhrzeit erst nach ausdrücklicher Bestätigung und startet sofort.
Gerätezustände bleiben erhalten; die Bestätigung weist darauf hin. Vorlagen setzen den 15.01./15.04./15.07./15.10.
um 06:00 Uhr im aktuellen Simulationsjahr und befüllen nur die Eingabe. Jeder Auftrag besitzt eine UUID und fünf
Sekunden Gültigkeit; der Master prüft Sitzung und Sequenz atomar gegen die Konsole und liefert für doppelte
Aufträge das gespeicherte Ergebnis zurück, sodass ein doppelt zugestellter Neustart keinen zweiten Lauf auslöst.

Der Start über die Web-App oder `start-all.ps1` aktiviert `--mqtt`; beim manuellen Start die Option ergänzen.
Für einen abweichenden Broker den Master mit `--mqtt-host`, `--mqtt-port` und gegebenenfalls `--mqtt-env`
passend zur Web-Konfiguration starten. Der von der Web-App gestartete Master übernimmt `Mqtt:Host`,
`Mqtt:Port` und `Mqtt:EnvFile` aus ihrer Konfiguration.
`Live/MasterControlClient.cs` teilt Zustand und einen ausstehenden Auftrag zwischen Browsern; der vorhandene
`MqttReceiver` transportiert Status, Befehle und Antworten. Master-Topics werden separat verarbeitet und
zählen nicht als Geräte-/Wettertopics des LiveStore. Keine zusätzliche direkte Verbindung zum Master.

Vertrag und Grenzen: [Master-MQTT-Vertrag](../../docs/Master-MQTT-Vertrag.md).
