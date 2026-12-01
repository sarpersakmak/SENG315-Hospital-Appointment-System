using Hospital.Data;
using Hospital.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Hospital.Messaging;

/// <summary>
/// Background subscriber: PSUBSCRIBE appointments:* and persist every delivered message to the
/// NotificationLogs table. It runs independently of the SOAP request that raised the event, which
/// is what makes the flow asynchronous: the API returns as soon as it has published.
/// </summary>
public sealed class RedisNotificationWorker(
    IConnectionMultiplexer redis,
    IDbContextFactory<HospitalDbContext> dbFactory,
    ILogger<RedisNotificationWorker> logger) : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var queue = await SubscribeWithRetryAsync(stoppingToken);
        if (queue is null) return;

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var message = await queue.ReadAsync(stoppingToken);
                try
                {
                    await ProcessMessageAsync(message.Channel.ToString(), message.Message.ToString(), stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // One bad message (or a transient DB error) must not stop the subscriber.
                    logger.LogError(ex, "[Redis SUB] Failed to persist message from '{Channel}'.", message.Channel);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        finally
        {
            await queue.UnsubscribeAsync();
            logger.LogInformation("[Redis SUB] Unsubscribed from '{Pattern}'.", RedisChannels.AllAppointmentsPattern);
        }
    }

    private async Task<ChannelMessageQueue?> SubscribeWithRetryAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var queue = await redis.GetSubscriber().SubscribeAsync(RedisChannels.AllAppointments);
                logger.LogInformation("[Redis SUB] Subscribed to pattern '{Pattern}'. Waiting for appointment events...",
                    RedisChannels.AllAppointmentsPattern);
                return queue;
            }
            catch (Exception ex)
            {
                logger.LogWarning("[Redis SUB] Subscribe failed ({Error}). Retrying in {Delay}s.", ex.Message, RetryDelay.TotalSeconds);
                try { await Task.Delay(RetryDelay, stoppingToken); }
                catch (OperationCanceledException) { return null; }
            }
        }
        return null;
    }

    /// <summary>Logs the event and stores it in NotificationLogs. Public so it can be unit tested without Redis.</summary>
    public async Task<NotificationLog> ProcessMessageAsync(string channel, string payload, CancellationToken ct = default)
    {
        var eventType = "Unknown";
        if (AppointmentEventSerializer.TryDeserialize(payload, out var evt))
        {
            eventType = evt.EventType;
            logger.LogInformation(
                "[Redis SUB] <- '{Channel}' {EventType}: appointment #{AppointmentId}, {Patient} with {Doctor} ({Department}) at {Time:yyyy-MM-dd HH:mm}",
                channel, evt.EventType, evt.AppointmentId, evt.PatientName, evt.DoctorName, evt.Department, evt.AppointmentTime);
        }
        else
        {
            logger.LogWarning("[Redis SUB] <- '{Channel}' non-standard payload stored as-is: {Payload}", channel, payload);
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var log = new NotificationLog
        {
            Channel = channel,
            EventType = eventType,
            MessagePayload = payload,
            ReceivedAt = DateTime.UtcNow,
        };
        db.NotificationLogs.Add(log);
        await db.SaveChangesAsync(ct);
        return log;
    }
}
