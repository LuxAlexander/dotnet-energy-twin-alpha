// LB05-Nachweis DC-Ladesäule: Gerätestand eines Laufs über die virtuelle Simulationszeit abfragen.
// Platzhalter ersetzen: <bucket>, <masterSession ohne Bindestriche>, <runId>, Zeitraum in Modellzeit (UTC).
// Beobachtet am 2026-12-13: bucket lb05-test-151b4c32, master_session fc45d267f90a407fa8b3ee3c77549525, run_id 1.
from(bucket: "<bucket>")
  |> range(start: 2026-01-15T06:37:30Z, stop: 2026-01-15T08:37:30Z)
  |> filter(fn: (r) => r._measurement == "charger" and r.device_id == "DC-01" and
                       r.master_session == "<masterSession>" and r.run_id == "<runId>")
  |> pivot(rowKey: ["_time"], columnKey: ["_field"], valueColumn: "_value")
