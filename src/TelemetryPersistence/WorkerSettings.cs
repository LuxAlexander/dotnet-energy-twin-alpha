using Microsoft.Extensions.Configuration;
using Shared.Config;

namespace TelemetryPersistence;

internal sealed record WorkerSettings(string Host, int Port, string ClientId, MqttCredentials Credentials,
    string WriteUrl, string Token)
{
    public static WorkerSettings? Load(IConfiguration config)
    {
        var host = config["Mqtt:Host"] ?? "127.0.0.1";
        var clientId = config["Mqtt:ClientId"] ?? "energytwin-lb05-weather-pilot";
        var portValue = config["Mqtt:Port"] ?? "1883";
        var org = config["Influx:Organization"];
        var bucket = config["Influx:Bucket"];
        var live = config.GetValue<bool>("Influx:Live");
        var token = LoadToken(config["Influx:TokenFile"]);
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(clientId) ||
            !int.TryParse(portValue, out var port) || port is < 1 or > 65535 ||
            string.IsNullOrWhiteSpace(org) || string.IsNullOrWhiteSpace(bucket) ||
            live != bucket.Equals("Live-Sim-Data", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(token) || token.Contains('\r') || token.Contains('\n') ||
            !Uri.TryCreate(config["Influx:Url"] ?? "http://127.0.0.1:8086", UriKind.Absolute, out var url) ||
            url.Scheme is not ("http" or "https") || url.UserInfo.Length != 0 || url.Query.Length != 0 || url.Fragment.Length != 0)
        {
            return null;
        }

        var envFile = config["Mqtt:EnvFile"] ?? (OutputPaths.RepositoryRoot is { } root
            ? Path.Combine(root, "docker", ".env") : null);
        var credentials = MqttCredentials.Resolve(null, envFile, Environment.GetEnvironmentVariable);
        var writeUrl = $"{url.AbsoluteUri.TrimEnd('/')}/api/v2/write?org={Uri.EscapeDataString(org)}&bucket={Uri.EscapeDataString(bucket)}&precision=ns";
        return new WorkerSettings(host, port, clientId, credentials, writeUrl, token);
    }

    private static string? LoadToken(string? path)
    {
        if (path is null) return Environment.GetEnvironmentVariable("ENERGYTWIN_INFLUX_TOKEN");
        try { return File.ReadAllText(path).Trim(); }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    public override string ToString() => $"MQTT {Host}:{Port} ({ClientId})";
}
