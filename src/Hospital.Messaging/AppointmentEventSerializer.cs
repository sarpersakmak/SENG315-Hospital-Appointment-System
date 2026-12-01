using System.Diagnostics.CodeAnalysis;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using Hospital.Messaging.Events;

namespace Hospital.Messaging;

public static class AppointmentEventSerializer
{
    // Keep Turkish characters (ş, ğ, ö, ...) readable in Redis and in the NotificationLogs table.
    private static readonly JsonSerializerOptions Options = new()
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        WriteIndented = false,
    };

    public static string Serialize(AppointmentEvent appointmentEvent) =>
        JsonSerializer.Serialize(appointmentEvent, Options);

    public static bool TryDeserialize(string? payload, [NotNullWhen(true)] out AppointmentEvent? appointmentEvent)
    {
        appointmentEvent = null;
        if (string.IsNullOrWhiteSpace(payload)) return false;
        try
        {
            appointmentEvent = JsonSerializer.Deserialize<AppointmentEvent>(payload, Options);
            return appointmentEvent is not null && !string.IsNullOrEmpty(appointmentEvent.EventType);
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
