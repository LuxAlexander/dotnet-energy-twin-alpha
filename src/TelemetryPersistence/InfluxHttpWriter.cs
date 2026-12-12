using System.Globalization;
using System.Net.Http.Headers;
using System.Text;

namespace TelemetryPersistence;

internal sealed class InfluxHttpWriter(HttpClient http, WorkerSettings settings) : ITelemetryWriter
{
    public async Task<WriteResult> WriteAsync(TelemetryPoint point, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, settings.WriteUrl);
            request.Headers.Authorization = new AuthenticationHeaderValue("Token", settings.Token);
            request.Content = new StringContent(Format(point), Encoding.UTF8, "text/plain");
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            return response.IsSuccessStatusCode ? new(true, "") : new(false, $"InfluxDB antwortet mit HTTP {(int)response.StatusCode}.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new(false, "Zeitlimit beim InfluxDB-Schreibzugriff.");
        }
        catch (HttpRequestException)
        {
            return new(false, "InfluxDB ist für den Schreibzugriff nicht erreichbar.");
        }
        catch (Exception ex) when (ex is ArgumentException or OverflowException or FormatException)
        {
            return new(false, "Messpunkt kann nicht als InfluxDB-Zeile geschrieben werden.");
        }
    }

    private static string Format(TelemetryPoint point)
    {
        if (point.Fields.Count == 0) throw new ArgumentException("Messpunkt hat keine Felder.");
        var tags = string.Concat(point.Tags.OrderBy(tag => tag.Key, StringComparer.Ordinal)
            .Select(tag => $",{Escape(tag.Key, true)}={Escape(tag.Value, true)}"));
        var fields = string.Join(',', point.Fields.Select(field => $"{Escape(field.Key, true)}={Field(field.Value)}"));
        long nanoseconds = checked((point.ModelTime.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100);
        return FormattableString.Invariant($"{Escape(point.Measurement, false)}{tags} {fields} {nanoseconds}");
    }

    private static string Field(object value) => value switch
    {
        double number when double.IsFinite(number) => number.ToString("R", CultureInfo.InvariantCulture),
        long integer => FormattableString.Invariant($"{integer}i"),
        bool flag => flag ? "true" : "false",
        string text => $"\"{Safe(text).Replace("\\", "\\\\").Replace("\"", "\\\"")}\"",
        _ => throw new ArgumentException("Nicht unterstützter Feldtyp.")
    };

    private static string Escape(string value, bool escapeEquals)
    {
        if (value.Length == 0) throw new ArgumentException("Leerer Name oder Tag.");
        var escaped = Safe(value).Replace("\\", "\\\\").Replace(",", "\\,").Replace(" ", "\\ ");
        return escapeEquals ? escaped.Replace("=", "\\=") : escaped;
    }

    private static string Safe(string value) => value.Contains('\r') || value.Contains('\n')
        ? throw new ArgumentException("Zeilenumbruch in Messpunkt.") : value;
}
