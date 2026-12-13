namespace TelemetryPersistence;

/// <summary>
/// Feldzuordnung der DC-Ladesäule nach der Feldliste im Zeitreihenvertrag LB05 (Verantwortlich: Susanne Lastowicka).
/// Schlüssel und Einheiten stammen aus dem Registerplan (<c>Modbus.Contracts.ChargerRegisters</c>) über das Gateway.
/// </summary>
internal sealed class ChargerFieldMap : IDeviceFieldMap
{
    /// <summary>Ladepunkt-Zustände, in denen ein Fahrzeug angesteckt ist: 1 angesteckt, 2 lädt, 3 fertig.</summary>
    private static readonly HashSet<long> VehiclePresent = [1, 2, 3];

    public string DeviceType => "Charger";

    public string Measurement => "charger";

    public IReadOnlyDictionary<string, object> Fields(DeviceReading reading)
    {
        var fields = new Dictionary<string, object>(StringComparer.Ordinal);
        DeviceFields.AddFloat(fields, reading, "wirkleistung", "kW");
        DeviceFields.AddFloat(fields, reading, "kumulierte_energie", "kWh");
        DeviceFields.AddFloat(fields, reading, "leistungsgrenze_der_saeule", "kW");

        for (int point = 1; point <= 2; point++)
        {
            string prefix = $"punkt_{point}_";
            var state = DeviceFields.Integer(reading, prefix + "zustand");
            if (state is { } s)
                fields[prefix + "zustand"] = s;
            DeviceFields.AddFloat(fields, reading, prefix + "leistung", "kW");
            DeviceFields.AddFloat(fields, reading, prefix + "temperatur", "°C");

            // Ohne Fahrzeug liefert das Register 0 – das ist kein Ladezustand, sondern eine Lücke
            var soc = DeviceFields.Read(reading, prefix + "soc", "%");
            if (soc is { } value && state is { } current && VehiclePresent.Contains(current))
                fields[prefix + "soc"] = value;
        }

        DeviceFields.AddInteger(fields, reading, "warteschlange", "Fahrzeuge");
        DeviceFields.AddInteger(fields, reading, "abgewiesene_fahrzeuge", "Fahrzeuge");
        DeviceFields.AddInteger(fields, reading, "betriebszustand");
        DeviceFields.AddInteger(fields, reading, "fehlercode");
        return fields;
    }
}
