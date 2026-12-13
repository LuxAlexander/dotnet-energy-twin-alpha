namespace TelemetryPersistence;

/// <summary>Fachliche Feldliste der PV-Anlage nach dem Zeitreihenvertrag LB05.</summary>
internal sealed class PvFieldMap : IDeviceFieldMap
{
    public string DeviceType => "PvPlant";
    public string Measurement => "pv";
    public bool UsesPvSession => true;

    public IReadOnlyDictionary<string, object> Fields(DeviceReading reading)
    {
        var fields = new Dictionary<string, object>(StringComparer.Ordinal);
        DeviceFields.AddInteger(fields, reading, "betriebszustand");
        DeviceFields.AddInteger(fields, reading, "fehlercode");
        DeviceFields.AddFloat(fields, reading, "wirkleistung", "kW");
        DeviceFields.AddFloat(fields, reading, "kumulierte_energie", "kWh");
        DeviceFields.AddFloat(fields, reading, "tagesenergie", "kWh");
        DeviceFields.AddFloat(fields, reading, "abschnittsenergie", "kWh");
        DeviceFields.AddFloat(fields, reading, "leistungsbegrenzung", "%");
        DeviceFields.AddFloat(fields, reading, "einstrahlung", "W/m²");
        DeviceFields.AddFloat(fields, reading, "modultemperatur", "°C");
        DeviceFields.AddFloat(fields, reading, "aussentemperatur", "°C");
        DeviceFields.AddFloat(fields, reading, "netzspannung", "V");
        DeviceFields.AddFloat(fields, reading, "verschmutzung", "%");
        DeviceFields.AddFloat(fields, reading, "alterung", "%");
        DeviceFields.AddFloat(fields, reading, "nennleistung", "kW");
        return fields;
    }
}
