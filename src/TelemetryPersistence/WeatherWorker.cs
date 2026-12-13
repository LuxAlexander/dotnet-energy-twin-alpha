using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MQTTnet;
using MQTTnet.Formatter;
using MQTTnet.Protocol;

namespace TelemetryPersistence;

internal sealed class TelemetryWorker(WorkerSettings settings, IEnumerable<IMessageMapper> mappers, ITelemetryWriter writer,
    IHostApplicationLifetime lifetime, ILogger<TelemetryWorker> log, ChangeTracker changes,
    StorageOperationReporter operations, IConfiguration config) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var factory = new MqttClientFactory();
        var options = new MqttClientOptionsBuilder()
            .WithTcpServer(settings.Host, settings.Port)
            .WithCredentials(settings.Credentials.User, settings.Credentials.Password)
            .WithClientId(settings.ClientId)
            .WithProtocolVersion(MqttProtocolVersion.V500)
            .WithCleanStart(false)
            .WithSessionExpiryInterval(3600)
            .WithTimeout(TimeSpan.FromSeconds(5))
            .Build();
        var subscriptionBuilder = factory.CreateSubscribeOptionsBuilder();
        foreach (var mapper in mappers)
            subscriptionBuilder.WithTopicFilter(filter => filter.WithTopic(mapper.TopicFilter)
                .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce));
        var subscriptions = subscriptionBuilder.Build();
        var readyFile = config["Telemetry:ReadyFile"];
        var connectionFailed = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            using var client = factory.CreateMqttClient();
            var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var failed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            client.DisconnectedAsync += _ => { disconnected.TrySetResult(); return Task.CompletedTask; };
            client.ApplicationMessageReceivedAsync += message => ProcessAsync(message, failed, stoppingToken);
            try
            {
                var connection = await client.ConnectAsync(options, stoppingToken);
                if (connection.ResultCode != MqttClientConnectResultCode.Success)
                    throw new InvalidOperationException("Broker-Anmeldung abgelehnt.");
                var reply = await client.SubscribeAsync(subscriptions, stoppingToken);
                if (reply.Items.Count == 0 || reply.Items.Any(item => item.ResultCode != MqttClientSubscribeResultCode.GrantedQoS1))
                    throw new InvalidOperationException("Broker hat nicht alle QoS-1-Abos bestätigt.");
                connectionFailed = false;
                if (readyFile is not null) await File.WriteAllTextAsync(readyFile, "MQTT QoS 1", stoppingToken);
                log.LogInformation("Telemetrie-Abos bereit (QoS 1).");
                await Task.WhenAny(disconnected.Task, failed.Task).WaitAsync(stoppingToken);
                if (failed.Task.IsCompletedSuccessfully)
                {
                    log.LogError("Worker beendet die Verarbeitung ohne Quittierung: {Reason}", await failed.Task);
                    Environment.ExitCode = 1;
                    lifetime.StopApplication();
                    break;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                if (!connectionFailed)
                {
                    log.LogWarning("RabbitMQ nicht erreichbar, Anmeldung/Abo fehlgeschlagen oder Verbindung beendet. Neuer Versuch folgt.");
                    connectionFailed = true;
                }
            }
            finally
            {
                if (readyFile is not null) File.Delete(readyFile);
                if (client.IsConnected)
                {
                    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    try { await client.DisconnectAsync(factory.CreateClientDisconnectOptionsBuilder().Build(), deadline.Token); }
                    catch (Exception ex) when (ex is not OutOfMemoryException) { }
                }
            }
            if (!stoppingToken.IsCancellationRequested)
            {
                try { await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken); }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            }
        }
    }

    private async Task ProcessAsync(MqttApplicationMessageReceivedEventArgs args, TaskCompletionSource<string> failed,
        CancellationToken cancellationToken)
    {
        args.AutoAcknowledge = false;
        if (failed.Task.IsCompleted || cancellationToken.IsCancellationRequested) return;

        try
        {
            var mapper = mappers.FirstOrDefault(candidate => candidate.Matches(args.ApplicationMessage.Topic));
            if (mapper is null)
            {
                await args.AcknowledgeAsync(cancellationToken);
                return;
            }
            MappedPoint? mapped;
            try
            {
                // Eine leere Veröffentlichung entfernt beim Wetterdienst einen gespeicherten Stand.
                if (args.ApplicationMessage.Payload.Length == 0)
                {
                    await args.AcknowledgeAsync(cancellationToken);
                    return;
                }
                if (args.ApplicationMessage.Payload.Length > 16_384) throw new FormatException();
                mapped = mapper.Map(args.ApplicationMessage.Topic, args.ApplicationMessage.ConvertPayloadToString());
            }
            catch (Exception ex) when (ex is JsonException or FormatException)
            {
                log.LogWarning("Ungültige Telemetrie-Nachricht verworfen (Abo {Filter}).", mapper.TopicFilter);
                await args.AcknowledgeAsync(cancellationToken);
                return;
            }

            if (mapped is not null)
            {
                if (!mapped.CheckpointOnly)
                {
                    var result = await writer.WriteAsync(mapped.Point, cancellationToken);
                    await operations.ObserveAsync(result, cancellationToken);
                    if (!result.Succeeded)
                    {
                        failed.TrySetResult(result.Reason);
                        return;
                    }
                }
                await changes.SaveAsync(mapped, cancellationToken);
                mapper.Written(mapped);
                if (!mapped.CheckpointOnly)
                    log.LogDebug("Telemetrie für {Source}, Lauf {Run}, Modellzeit {ModelTime} gespeichert.",
                        mapped.Source, mapped.RunId, mapped.Point.ModelTime);
            }
            await args.AcknowledgeAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            failed.TrySetResult("Verarbeitung oder MQTT-Quittierung fehlgeschlagen.");
        }
    }
}
