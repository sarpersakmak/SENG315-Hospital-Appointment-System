using System.Text.Json;
using Hospital.Messaging;
using Hospital.Messaging.Events;
using Hospital.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using StackExchange.Redis;

namespace Hospital.Tests.Messaging;

public class AppointmentEventSerializationTests
{
    private static AppointmentEvent SampleEvent(string type = AppointmentEventTypes.Confirmed) =>
        AppointmentEvent.Create(type, 42, "Deniz Şahin", "Prof. Dr. Deniz Cantürk", "Cardiology",
            new DateTime(2026, 12, 1, 9, 30, 0));

    [Fact]
    public void Serialize_ProducesJsonWithAllContractFields()
    {
        var json = AppointmentEventSerializer.Serialize(SampleEvent());
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        foreach (var name in new[] { "EventId", "EventType", "AppointmentId", "PatientName", "DoctorName",
                                     "Department", "AppointmentTime", "Timestamp" })
            Assert.True(root.TryGetProperty(name, out _), $"missing {name}");

        Assert.Equal("AppointmentConfirmed", root.GetProperty("EventType").GetString());
        Assert.Equal(42, root.GetProperty("AppointmentId").GetInt32());
        Assert.Equal("2026-12-01T09:30:00", root.GetProperty("AppointmentTime").GetString());
        Assert.Contains("Deniz Cantürk", json); // Turkish characters are not \u-escaped
    }

    [Fact]
    public void Serialize_ThenDeserialize_RoundTrips()
    {
        var original = SampleEvent(AppointmentEventTypes.Cancelled);
        Assert.True(AppointmentEventSerializer.TryDeserialize(AppointmentEventSerializer.Serialize(original), out var copy));
        Assert.Equal(original.EventId, copy.EventId);
        Assert.Equal(original.EventType, copy.EventType);
        Assert.Equal(original.PatientName, copy.PatientName);
        Assert.Equal(original.AppointmentTime, copy.AppointmentTime);
        Assert.Equal(original.Timestamp, copy.Timestamp);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("{\"foo\":1}")]
    public void TryDeserialize_RejectsNonEventPayloads(string? payload)
    {
        Assert.False(AppointmentEventSerializer.TryDeserialize(payload, out _));
    }

    [Theory]
    [InlineData(AppointmentEventTypes.Confirmed, "appointments:confirmed")]
    [InlineData(AppointmentEventTypes.Cancelled, "appointments:cancelled")]
    public void Channels_AreRoutedByEventType(string eventType, string expectedChannel)
    {
        Assert.Equal(expectedChannel, RedisChannels.ForEventType(eventType));
    }

    [Fact]
    public void Channels_UnknownEventTypeThrows()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RedisChannels.ForEventType("Rescheduled"));
    }
}

public class RedisAppointmentPublisherTests
{
    [Fact]
    public async Task PublishAsync_SendsJsonToConfirmedChannel()
    {
        RedisChannel? sentChannel = null;
        RedisValue sentPayload = default;
        var subscriber = new Mock<ISubscriber>();
        subscriber
            .Setup(s => s.PublishAsync(It.IsAny<RedisChannel>(), It.IsAny<RedisValue>(), It.IsAny<CommandFlags>()))
            .Callback<RedisChannel, RedisValue, CommandFlags>((channel, payload, _) => (sentChannel, sentPayload) = (channel, payload))
            .ReturnsAsync(1);
        var redis = new Mock<IConnectionMultiplexer>();
        redis.Setup(r => r.GetSubscriber(It.IsAny<object>())).Returns(subscriber.Object);

        var publisher = new RedisAppointmentPublisher(redis.Object, NullLogger<RedisAppointmentPublisher>.Instance);
        var evt = AppointmentEvent.Create(AppointmentEventTypes.Confirmed, 7, "P", "D", "Neurology", DateTime.Today);

        var ok = await publisher.PublishAsync(evt);

        Assert.True(ok);
        Assert.Equal("appointments:confirmed", sentChannel.ToString());
        Assert.True(AppointmentEventSerializer.TryDeserialize(sentPayload.ToString(), out var received));
        Assert.Equal(evt.EventId, received.EventId);
    }

    [Fact]
    public async Task PublishAsync_ReturnsFalse_WhenRedisIsUnavailable()
    {
        var subscriber = new Mock<ISubscriber>();
        subscriber
            .Setup(s => s.PublishAsync(It.IsAny<RedisChannel>(), It.IsAny<RedisValue>(), It.IsAny<CommandFlags>()))
            .ThrowsAsync(new RedisConnectionException(ConnectionFailureType.UnableToConnect, "No connection is available"));
        var redis = new Mock<IConnectionMultiplexer>();
        redis.Setup(r => r.GetSubscriber(It.IsAny<object>())).Returns(subscriber.Object);

        var publisher = new RedisAppointmentPublisher(redis.Object, NullLogger<RedisAppointmentPublisher>.Instance);
        var ok = await publisher.PublishAsync(
            AppointmentEvent.Create(AppointmentEventTypes.Cancelled, 1, "P", "D", "Dermatology", DateTime.Today));

        Assert.False(ok); // logged, not thrown: the booking is already committed
    }
}

public class RedisNotificationWorkerTests
{
    [Fact]
    public async Task ProcessMessageAsync_PersistsEventIntoNotificationLogs()
    {
        var factory = new InMemoryDbContextFactory();
        var worker = new RedisNotificationWorker(Mock.Of<IConnectionMultiplexer>(), factory,
            NullLogger<RedisNotificationWorker>.Instance);
        var payload = AppointmentEventSerializer.Serialize(
            AppointmentEvent.Create(AppointmentEventTypes.Confirmed, 5, "Deniz", "Dr. X", "Orthopedics", DateTime.Today));

        await worker.ProcessMessageAsync(RedisChannels.Confirmed, payload);

        await using var db = factory.CreateDbContext();
        var log = await db.NotificationLogs.SingleAsync();
        Assert.Equal("appointments:confirmed", log.Channel);
        Assert.Equal("AppointmentConfirmed", log.EventType);
        Assert.Equal(payload, log.MessagePayload);
        Assert.Equal(DateTimeKind.Utc, log.ReceivedAt.Kind);
    }

    [Fact]
    public async Task ProcessMessageAsync_StoresForeignPayloadAsUnknown()
    {
        var factory = new InMemoryDbContextFactory();
        var worker = new RedisNotificationWorker(Mock.Of<IConnectionMultiplexer>(), factory,
            NullLogger<RedisNotificationWorker>.Instance);

        await worker.ProcessMessageAsync("appointments:test", "manual message from redis-cli");

        await using var db = factory.CreateDbContext();
        var log = await db.NotificationLogs.SingleAsync();
        Assert.Equal("Unknown", log.EventType);
        Assert.Equal("manual message from redis-cli", log.MessagePayload);
    }
}

public class RedisConnectionFactoryTests
{
    [Fact]
    public void CreateOptions_ParsesUpstashTlsUrl()
    {
        var options = RedisConnectionFactory.CreateOptions("rediss://default:s3cr%2Bt@eu1-relaxed-cat-12345.upstash.io:6379");

        Assert.True(options.Ssl);
        Assert.Equal("eu1-relaxed-cat-12345.upstash.io", options.SslHost);
        Assert.Equal("default", options.User);
        Assert.Equal("s3cr+t", options.Password);
        Assert.Equal("eu1-relaxed-cat-12345.upstash.io:6379", options.EndPoints.Single().ToString()!.Split('/').Last());
        Assert.False(options.AbortOnConnectFail);
    }

    [Fact]
    public void CreateOptions_ParsesPlainUrlAndNativeConfig()
    {
        var plain = RedisConnectionFactory.CreateOptions("redis://:pw@redis:6379/2");
        Assert.False(plain.Ssl);
        Assert.Equal("pw", plain.Password);
        Assert.Equal(2, plain.DefaultDatabase);

        var native = RedisConnectionFactory.CreateOptions("localhost:6380,password=abc");
        Assert.Equal("abc", native.Password);
        Assert.False(native.AbortOnConnectFail);

        var fallback = RedisConnectionFactory.CreateOptions(null);
        Assert.Contains("6380", fallback.EndPoints.Single().ToString());
    }
}
