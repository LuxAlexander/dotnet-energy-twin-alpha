using Shared.Config;

namespace EnergyTwin.Web.History;

internal static class LiveHistoryConfiguration
{
    public const string Bucket = "Live-Sim-Data";

    public static string Organization()
    {
        var path = RepositoryPath(".env");
        return Environment.GetEnvironmentVariable("INFLUXDB_ORG") ??
            (path is not null && File.Exists(path) ? MqttCredentials.ReadEnvFile(path).GetValueOrDefault("INFLUXDB_ORG") : null)
            ?? "dotnet";
    }

    public static string? ReadToken()
    {
        var path = RepositoryPath("telemetry-secrets", "read.token");
        if (path is null) return null;
        try { return File.ReadAllText(path).Trim(); }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    public static string? StatePath(string name) => RepositoryPath("telemetry-state", name);

    private static string? RepositoryPath(params string[] parts) => OutputPaths.RepositoryRoot is { } root
        ? Path.Combine([root, "docker", .. parts])
        : null;
}
