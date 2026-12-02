using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EnergyTwin.Web.Management;

/// <summary>Erzeugt einen gezielt adressierbaren Geräte-Service im gemeinsamen Compose-Projekt.</summary>
internal sealed class SimulatorCompose(string kind, string id)
{
    public const string Project = "energytwin";
    private const string ProjectLabel = "com.docker.compose.project";
    private const string ServiceLabel = "com.docker.compose.service";
    private readonly string _hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id))).ToLowerInvariant();
    private readonly string _slug = Slug(id);
    private string ServiceKind => kind switch { "dc" => "ladesaeule", "kh" => "kuehlhaus", _ => kind };
    public string Service => $"{ServiceKind}-{_slug}-{_hash[..12]}";
    public string ContainerName => $"{Project}-{Service}";
    public string LegacyName => $"{Project}-{kind}-{_hash[..24]}";

    public bool Matches(JsonElement container, JsonElement labels) =>
        container.GetProperty("Name").GetString() switch
        {
            var name when name == "/" + LegacyName => !labels.TryGetProperty(ProjectLabel, out _),
            var name when name == "/" + ContainerName => labels.TryGetProperty(ProjectLabel, out var project)
                && project.GetString() == Project && labels.TryGetProperty(ServiceLabel, out var service) && service.GetString() == Service,
            _ => false
        };

    public string[] CreateArguments(string definition) =>
    [
        // Derselbe Projektname und Ordner wie für die Infrastruktur, ohne deren Dienste oder Zugangsdaten zu laden.
        "compose", "--project-name", Project, "--project-directory", Path.Combine(ProcessManager.FindRoot(), "docker"),
        "--env-file", Path.Combine(Path.GetDirectoryName(definition)!, "compose.env"), "--file", definition,
        "up", "--no-start", "--no-deps", "--no-build", "--pull", "never", "--no-recreate", Service
    ];

    public static void ProtectOtherServices(ProcessStartInfo info)
    {
        // Der einzelne Geräte-Zusatz listet andere Simulatoren nicht. Compose darf sie nicht als Waisen entfernen.
        info.Environment["COMPOSE_REMOVE_ORPHANS"] = "false";
        info.Environment["COMPOSE_IGNORE_ORPHANS"] = "true";
    }

    public async Task<string> WriteAsync(string directory, string image, string runLabel, string deviceLabel,
        string controlEnvironment, int modbusPort, int controlPort, string hostOutput, string dataTarget,
        string controlDirectory, string controlTarget, string[] arguments, CancellationToken cancellationToken)
    {
        var service = new
        {
            image,
            container_name = ContainerName,
            network_mode = "bridge",
            restart = "no",
            labels = new Dictionary<string, string> { [runLabel] = Path.GetFileName(directory), [deviceLabel] = Escape(id) },
            environment = new Dictionary<string, string> { [controlEnvironment] = "1" },
            ports = new[] { Port(modbusPort, modbusPort.ToString(CultureInfo.InvariantCulture)), Port(controlPort, null) },
            volumes = new[] { Mount(hostOutput, dataTarget), Mount(controlDirectory, controlTarget) },
            command = arguments.Select(Escape).ToArray()
        };
        // JSON ist gültige Compose-Syntax. Lange Port- und Mount-Form vermeidet Mehrdeutigkeit bei Windows-Pfaden.
        var definition = Path.Combine(directory, "compose.json");
        await File.WriteAllTextAsync(Path.Combine(directory, "compose.env"), "", cancellationToken);
        await File.WriteAllTextAsync(definition, JsonSerializer.Serialize(new { services = new Dictionary<string, object> { [Service] = service } },
            new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull }), cancellationToken);
        return definition;
    }

    private static string Escape(string value) => value.Replace("$", "$$", StringComparison.Ordinal);
    private static object Port(int target, string? published) => new { target, published, host_ip = "127.0.0.1", protocol = "tcp" };
    private static object Mount(string source, string target) => new { type = "bind", source = Escape(source), target, bind = new { create_host_path = false } };
    private static string Slug(string id)
    {
        var slug = Regex.Replace(id.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        return slug.Length == 0 ? "instanz" : slug;
    }
}
