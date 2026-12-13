namespace EnergyTwin.Web.History;

// Feste Feldlisten aus dem Zeitreihenvertrag; keine frei wählbaren Flux-Ausdrücke.
internal sealed record DeviceMeasurement(string Name, string Label, IReadOnlyList<string> Fields)
{
    public static readonly DeviceMeasurement Pv = new("pv", "PV-Anlage",
        ["betriebszustand", "fehlercode", "wirkleistung", "kumulierte_energie", "tagesenergie", "abschnittsenergie",
         "leistungsbegrenzung", "einstrahlung", "modultemperatur", "aussentemperatur", "netzspannung", "verschmutzung",
         "alterung", "nennleistung"]);

    public static IReadOnlyList<DeviceMeasurement> All { get; } = [Pv,
        new("charger", "DC-Ladesäule", ["wirkleistung", "kumulierte_energie", "leistungsgrenze_der_saeule",
            "punkt_1_zustand", "punkt_1_leistung", "punkt_1_temperatur", "punkt_1_soc",
            "punkt_2_zustand", "punkt_2_leistung", "punkt_2_temperatur", "punkt_2_soc",
            "warteschlange", "abgewiesene_fahrzeuge", "betriebszustand", "fehlercode"]),
        new("battery", "Batteriespeicher", ["wirkleistung", "kumulierte_energie", "entladene_energie", "ladezustand_soc",
            "temperatur", "vollzyklen", "kapazitaet", "max_ladeleistung", "max_entladeleistung", "soc_minimum", "soc_maximum",
            "leistungssollwert", "betriebsmodus", "geraetezustand", "betriebszustand", "fehlercode"]),
        new("cold_room", "Kühlhaus", ["wirkleistung", "kumulierte_energie", "solltemperatur", "tuer", "raumtemperatur",
            "aussentemperatur", "kompressor", "kaelteleistung", "laufzeit", "betriebszustand", "fehlercode"])];
}
