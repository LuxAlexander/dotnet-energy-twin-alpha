namespace TelemetryPersistence;

/// <summary>
/// Feldzuordnung des Kühlhauses nach der Feldliste im Zeitreihenvertrag LB05 (Verantwortlich: Dominik Zach).
/// Der Gerätetyp im MQTT-Umschlag ist <c>IndustrialConsumer</c> (Registerwert 5), nicht <c>Kuehlhaus</c>.
/// </summary>
internal sealed class KuehlhausFieldMap : IDeviceFieldMap
{
    public string DeviceType => "IndustrialConsumer";

    public string Measurement => "cold_room";

    public IReadOnlyDictionary<string, object> Fields(DeviceReading reading)
    {
        var fields = new Dictionary<string, object>(StringComparer.Ordinal);
        DeviceFields.AddFloat(fields, reading, "wirkleistung", "kW");
        DeviceFields.AddFloat(fields, reading, "kumulierte_energie", "kWh");
        DeviceFields.AddFloat(fields, reading, "solltemperatur", "°C");
        DeviceFields.AddInteger(fields, reading, "tuer");
        DeviceFields.AddFloat(fields, reading, "raumtemperatur", "°C");
        DeviceFields.AddFloat(fields, reading, "aussentemperatur", "°C");
        DeviceFields.AddInteger(fields, reading, "kompressor");
        DeviceFields.AddFloat(fields, reading, "kaelteleistung", "kW");
        DeviceFields.AddFloat(fields, reading, "laufzeit", "h");
        DeviceFields.AddInteger(fields, reading, "betriebszustand");
        DeviceFields.AddInteger(fields, reading, "fehlercode");
        return fields;
    }
}
