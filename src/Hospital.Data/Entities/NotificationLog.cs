namespace Hospital.Data.Entities;

/// <summary>
/// A Redis Pub/Sub message as received by the background subscriber. Each row proves that an
/// event travelled API → Redis → subscriber → database asynchronously.
/// </summary>
public class NotificationLog
{
    public int Id { get; set; }
    public string Channel { get; set; } = string.Empty;
    public string EventType { get; set; } = string.Empty;
    public string MessagePayload { get; set; } = string.Empty;
    public DateTime ReceivedAt { get; set; } = DateTime.UtcNow;
}
