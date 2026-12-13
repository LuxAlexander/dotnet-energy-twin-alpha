using Modbus.Contracts;
using ModbusRabbitGateway;
using TelemetryPersistence;

namespace TelemetryPersistence.Tests;

/// <summary>
/// Ladesäule vom Register bis zum InfluxDB-Punkt: Die Nachricht baut der echte <see cref="MessageBuilder"/> des Gateways,
/// gelesen wird sie vom <see cref="DeviceMessageMapper"/> mit <see cref="ChargerFieldMap"/>.
/// </summary>
public sealed class ChargerMappingTests
{
    private static readonly Guid MasterA = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");
    private static readonly Guid MasterB = Guid.Parse("f0e1d2c3-b4a5-9687-7869-5a4b3c2d1e0f");
    private static readonly DateTime SimTime = new(2026, 1, 15, 6, 0, 0);
    private static readonly DeviceEndpoint Charger = new("DC-01", "127.0.0.1", 1502);
    private const string Topic = "energytwin/devices/DC-01/measurements";

    private readonly DeviceMessageMapper _mapper = new([new ChargerFieldMap()]);

    /// <summary>Register einer laufenden, synchronen Säule: Punkt 1 lädt (SOC 63,4 %), Punkt 2 frei.</summary>
    private static ushort[] Registers(Guid? session = null, DateTime? simTime = null, int runId = 1, ushort counter = 7,
        TimeStatus status = TimeStatus.Synced, bool running = true, float power = 187.5f, ushort point2State = 0)
    {
        var r = new ushort[CommonRegisters.TotalRegisters];
        r[CommonRegisters.DeviceType] = (ushort)DeviceType.Charger;
        r[CommonRegisters.DeviceInstance] = 1;
        r[CommonRegisters.OperatingState] = (ushort)OperatingState.Running;
        SetFloat(r, CommonRegisters.ActivePower, power);
        SetFloat(r, CommonRegisters.Energy, 1243.82f);
        RegisterCodec.EncodeUInt32(RegisterCodec.ToSeconds(simTime ?? SimTime)).CopyTo(r, CommonRegisters.ModelTime);
        r[CommonRegisters.RunId] = (ushort)runId;
        r[CommonRegisters.Sequence] = 412;
        r[CommonRegisters.TimeStatus] = (ushort)status;
        r[CommonRegisters.SimulationRunning] = (ushort)(running ? 1 : 0);
        SetFloat(r, CommonRegisters.Speed, 600);
        r[CommonRegisters.PowerSwitch] = 1;
        SetFloat(r, ChargerRegisters.PowerLimit, 200);
        int p1 = ChargerRegisters.PointBase, p2 = p1 + ChargerRegisters.PointStride;
        r[p1 + ChargerRegisters.PointState] = 2;                                      // lädt
        SetFloat(r, p1 + ChargerRegisters.PointPower, 150);
        SetFloat(r, p1 + ChargerRegisters.PointSoc, 63.4f);
        SetFloat(r, p1 + ChargerRegisters.PointTemperature, 41.5f);
        r[p2 + ChargerRegisters.PointState] = point2State;
        SetFloat(r, p2 + ChargerRegisters.PointTemperature, 20);
        r[ChargerRegisters.QueueLength] = 1;
        r[ChargerRegisters.RejectedVehicles] = 3;
        if (session is { } s)
        {
            RegisterCodec.EncodeGuid(s).CopyTo(r, CommonRegisters.MasterSession);
            r[CommonRegisters.StateCounterBegin] = counter;
            r[CommonRegisters.StateCounterEnd] = counter;
        }
        return r;
    }

    private static void SetFloat(ushort[] registers, int address, float value) =>
        RegisterCodec.EncodeFloat32(value).CopyTo(registers, address);

    private static string Json(ushort[] registers, DeviceTracker? tracker = null) =>
        MessageJson.Serialize(MessageBuilder.Build(Charger, registers, DateTimeOffset.UtcNow, tracker ?? new DeviceTracker(),
            QualitySettings.Default).Message ?? throw new Xunit.Sdk.XunitException("keine Nachricht"));

    private MappedPoint MapAndWrite(ushort[] registers)
    {
        var mapped = _mapper.Map(Topic, Json(registers)) ?? throw new Xunit.Sdk.XunitException("kein Messpunkt");
        _mapper.Written(mapped);
        return mapped;
    }

    [Fact]
    public void GatewayMessage_BecomesChargerPoint_WithRunTagsAndModelTime()
    {
        var point = MapAndWrite(Registers(MasterA)).Point;

        Assert.Equal("charger", point.Measurement);
        Assert.Equal(new DateTimeOffset(SimTime, TimeSpan.Zero), point.ModelTime);           // Modellzeit, nicht Abfragezeit
        Assert.Equal("DC-01", point.Tags["device_id"]);
        Assert.Equal("00112233445566778899aabbccddeeff", point.Tags["master_session"]);
        Assert.Equal("1", point.Tags["run_id"]);
        Assert.Equal(3, point.Tags.Count);
    }

    [Fact]
    public void Fields_FollowTheFieldList_WithTypes()
    {
        var fields = MapAndWrite(Registers(MasterA)).Point.Fields;

        Assert.Equal(187.5, fields["wirkleistung"]);
        Assert.Equal(1243.82, fields["kumulierte_energie"]);
        Assert.Equal(200.0, fields["leistungsgrenze_der_saeule"]);
        Assert.Equal(2L, fields["punkt_1_zustand"]);
        Assert.Equal(150.0, fields["punkt_1_leistung"]);
        Assert.Equal(63.4, fields["punkt_1_soc"]);
        Assert.Equal(41.5, fields["punkt_1_temperatur"]);
        Assert.Equal(1L, fields["warteschlange"]);
        Assert.Equal(3L, fields["abgewiesene_fahrzeuge"]);
        Assert.Equal(2L, fields["betriebszustand"]);
        Assert.Equal(0L, fields["fehlercode"]);
        Assert.Equal(412L, fields["seq"]);
        Assert.Equal("DC-01:00112233445566778899aabbccddeeff:1:1768456800:7", fields["message_id"]);
        Assert.Equal("good", fields["quality"]);

        // nicht in der Feldliste
        foreach (var excluded in new[] { "ein_aus", "tempo", "letzter_schreibfehler", "adresse_des_letzten_schreibzugriffs" })
            Assert.False(fields.ContainsKey(excluded), excluded);
    }

    [Theory]
    [InlineData((ushort)0, false)]   // frei
    [InlineData((ushort)1, true)]    // angesteckt
    [InlineData((ushort)3, true)]    // fertig
    [InlineData((ushort)4, false)]   // Störung
    public void Soc_IsStoredOnlyWithVehiclePresent(ushort point2State, bool stored)
    {
        var fields = MapAndWrite(Registers(MasterA, point2State: point2State)).Point.Fields;

        Assert.Equal(stored, fields.ContainsKey("punkt_2_soc"));
        Assert.Equal((long)point2State, fields["punkt_2_zustand"]);
    }

    [Fact]
    public void OldDeviceWithoutRunIdentity_IsNotHistorized()
    {
        Assert.Null(_mapper.Map(Topic, Json(Registers(session: null))));
    }

    [Theory]
    [InlineData(TimeStatus.Standalone, true)]
    [InlineData(TimeStatus.MasterLost, false)]
    [InlineData(TimeStatus.NoTime, false)]
    public void StandaloneMasterLostAndNoTime_GiveNoPoint(TimeStatus status, bool running)
    {
        Assert.Null(_mapper.Map(Topic, Json(Registers(MasterA, status: status, running: running))));
    }

    [Fact]
    public void Stale_GivesNoPoint()
    {
        var tracker = new DeviceTracker();
        var registers = Registers(MasterA);
        MessageBuilder.Build(Charger, registers, DateTimeOffset.UtcNow, tracker, QualitySettings.Default);
        var stale = MessageBuilder.Build(Charger, registers, DateTimeOffset.UtcNow.AddSeconds(10), tracker, QualitySettings.Default).Message!;

        Assert.Equal("stale", stale.QualityReason);
        Assert.Null(_mapper.Map(Topic, MessageJson.Serialize(stale)));
    }

    [Fact]
    public void InvalidValue_KeepsValidFields_AndLeavesTheGap()
    {
        var point = MapAndWrite(Registers(MasterA, power: float.NaN)).Point;

        Assert.False(point.Fields.ContainsKey("wirkleistung"));                           // Lücke, nie 0 kW
        Assert.Equal(1243.82, point.Fields["kumulierte_energie"]);
        Assert.Equal(("uncertain", "invalidValue"), (point.Fields["quality"], point.Fields["quality_reason"]));
    }

    [Fact]
    public void SameStateAgain_AndChangeAtSameModelTime_GiveNoSecondPoint()
    {
        MapAndWrite(Registers(MasterA));

        Assert.Null(_mapper.Map(Topic, Json(Registers(MasterA))));                        // Pause / Wiederzustellung
        Assert.Null(_mapper.Map(Topic, Json(Registers(MasterA, counter: 8, power: 120)))); // Ereignis, kein Messpunkt
        Assert.NotNull(_mapper.Map(Topic, Json(Registers(MasterA, SimTime.AddMinutes(1), counter: 9))));
    }

    /// <summary>Abnahme Frage 22: Master B beginnt wieder bei Lauf 1 und derselben Modellzeit – eigener Punkt mit eigener Sitzung.</summary>
    [Fact]
    public void NewMasterWithSameRunAndTime_IsASeparatePoint()
    {
        var fromA = MapAndWrite(Registers(MasterA)).Point;
        var fromB = MapAndWrite(Registers(MasterB)).Point;

        Assert.Equal(fromA.ModelTime, fromB.ModelTime);
        Assert.Equal(fromA.Tags["run_id"], fromB.Tags["run_id"]);
        Assert.NotEqual(fromA.Tags["master_session"], fromB.Tags["master_session"]);      // keine Überschreibung in InfluxDB
    }

    [Fact]
    public void OtherDeviceTypes_AreAcknowledgedWithoutPoint_UntilTheirMapExists()
    {
        var mapper = new DeviceMessageMapper([]);

        Assert.Null(mapper.Map(Topic, Json(Registers(MasterA))));
    }

    [Theory]
    [InlineData("energytwin/devices/DC-02/measurements")]                                 // Topic passt nicht zur Geräte-ID
    public void TopicMismatch_IsRejected(string topic)
    {
        Assert.Throws<FormatException>(() => _mapper.Map(topic, Json(Registers(MasterA))));
    }

    [Fact]
    public void WrongUnit_IsRejected_InsteadOfStoringAnotherQuantity()
    {
        string json = Json(Registers(MasterA)).Replace("\"unit\":\"kWh\"", "\"unit\":\"Wh\"");

        Assert.Throws<FormatException>(() => _mapper.Map(Topic, json));
    }

    /// <summary>
    /// Punktidentität = Measurement + Tags + Zeitstempel. Dieselbe Nachricht nach einem Worker-Neustart (neuer Mapper ohne
    /// Gedächtnis, z. B. Wiederzustellung ohne Quittung) ergibt denselben Punkt; InfluxDB überschreibt ihn mit gleichen Werten.
    /// </summary>
    [Fact]
    public void Redelivery_AfterWorkerRestart_GivesTheIdenticalPoint()
    {
        string json = Json(Registers(MasterA));
        var first = _mapper.Map(Topic, json)!.Point;
        var again = new DeviceMessageMapper([new ChargerFieldMap()]).Map(Topic, json)!.Point;

        Assert.Equal(first.Measurement, again.Measurement);
        Assert.Equal(first.ModelTime, again.ModelTime);
        Assert.Equal(first.Tags, again.Tags);
        Assert.Equal(first.Fields, again.Fields);
    }

    /// <summary>Wiederholter Lauf (neuer Lauf, gleicher virtueller Zeitraum): eigener Punkt, früherer Lauf bleibt erhalten.</summary>
    [Fact]
    public void RepeatedRunOverSamePeriod_IsKeptApart()
    {
        var run1 = MapAndWrite(Registers(MasterA, runId: 1)).Point;
        var run2 = MapAndWrite(Registers(MasterA, runId: 2)).Point;

        Assert.Equal(run1.ModelTime, run2.ModelTime);
        Assert.NotEqual(run1.Tags["run_id"], run2.Tags["run_id"]);
    }

    [Fact]
    public void Tags_ContainNoMessageSpecificValues()
    {
        // seq, message_id und Qualität sind Fields: Sonst entstünde bei Wiederholung oder Qualitätswechsel eine neue Reihe.
        var point = MapAndWrite(Registers(MasterA)).Point;

        Assert.Equal(["device_id", "master_session", "run_id"], point.Tags.Keys.Order());
    }

    public static TheoryData<string, string> InvalidMessages => new()
    {
        { "kein JSON", "{" },
        { "falsche Schemaversion", "\"schemaVersion\":1|\"schemaVersion\":2" },
        { "unbekannte Qualität", "\"quality\":\"good\"|\"quality\":\"great\"" },
        { "unbekannter Grund", "\"qualityReason\":\"running\"|\"qualityReason\":\"fine\"" },
        { "ungültige Geräte-ID", "\"deviceId\":\"DC-01\"|\"deviceId\":\"DC 01\"" },
        { "Messwerte fehlen", "\"measurements\":[|\"other\":[" },
        { "Schlüssel doppelt", "\"key\":\"wirkleistung\"|\"key\":\"kumulierte_energie\"" },
        { "Schlüssel fehlt", "\"key\":\"warteschlange\"|\"key\":\"warteschlange_alt\"" },
        { "Zustand keine Ganzzahl", "\"key\":\"punkt_1_zustand\",\"name\":\"Punkt 1: Zustand\",\"address\":22,\"value\":2|\"key\":\"punkt_1_zustand\",\"name\":\"Punkt 1: Zustand\",\"address\":22,\"value\":2.5" },
    };

    /// <summary>Ungültige Nachrichten werfen <see cref="FormatException"/> oder <c>JsonException</c>; der Worker meldet und quittiert sie.</summary>
    [Theory]
    [MemberData(nameof(InvalidMessages))]
    public void InvalidMessage_IsRejected(string reason, string change)
    {
        string json = Json(Registers(MasterA));
        if (change.Split('|') is [var from, var to])
        {
            Assert.Contains(from, json);                                                  // Testdaten passen zur echten Nachricht
            json = json.Replace(from, to);
        }
        else
            json = change;

        var ex = Record.Exception(() => _mapper.Map(Topic, json));
        Assert.True(ex is FormatException or System.Text.Json.JsonException, $"{reason}: {ex?.GetType().Name ?? "keine Ausnahme"}");
    }

    [Fact]
    public void ForgedMessageId_IsRejected()
    {
        string json = Json(Registers(MasterA)).Replace("\"messageId\":\"DC-01:", "\"messageId\":\"DC-09:");

        Assert.Throws<FormatException>(() => _mapper.Map(Topic, json));
    }
}
