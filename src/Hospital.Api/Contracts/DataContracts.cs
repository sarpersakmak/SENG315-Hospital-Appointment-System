using System.Runtime.Serialization;

namespace Hospital.Api.Contracts;

// DataContractSerializer reads elements in a fixed order, so every member has an explicit Order.
// SOAP clients (the frontend, soap-requests.http, SoapUI) must send elements in this order.

[DataContract(Namespace = ContractNamespaces.Service)]
public class PatientRequestDto
{
    [DataMember(Order = 1)] public string? FullName { get; set; }
    [DataMember(Order = 2)] public string? NationalId { get; set; }
    [DataMember(Order = 3)] public string? Phone { get; set; }
    [DataMember(Order = 4)] public string? Email { get; set; }
}

[DataContract(Namespace = ContractNamespaces.Service)]
public class PatientDto
{
    [DataMember(Order = 1)] public int Id { get; set; }
    [DataMember(Order = 2)] public string FullName { get; set; } = string.Empty;
    [DataMember(Order = 3)] public string NationalId { get; set; } = string.Empty;
    [DataMember(Order = 4)] public string Phone { get; set; } = string.Empty;
    [DataMember(Order = 5)] public string Email { get; set; } = string.Empty;
    [DataMember(Order = 6)] public DateTime CreatedAt { get; set; }
}

[DataContract(Namespace = ContractNamespaces.Service)]
public class DoctorDto
{
    [DataMember(Order = 1)] public int Id { get; set; }
    [DataMember(Order = 2)] public string FullName { get; set; } = string.Empty;
    [DataMember(Order = 3)] public string Department { get; set; } = string.Empty;
    [DataMember(Order = 4)] public string Title { get; set; } = string.Empty;
}

[DataContract(Namespace = ContractNamespaces.Service)]
public class DoctorAvailabilityDto
{
    [DataMember(Order = 1)] public int Id { get; set; }
    [DataMember(Order = 2)] public int DoctorId { get; set; }
    /// <summary>yyyy-MM-dd</summary>
    [DataMember(Order = 3)] public string AvailableDate { get; set; } = string.Empty;
    /// <summary>HH:mm (hospital local time)</summary>
    [DataMember(Order = 4)] public string StartTime { get; set; } = string.Empty;
    [DataMember(Order = 5)] public string EndTime { get; set; } = string.Empty;
    [DataMember(Order = 6)] public bool IsBooked { get; set; }
}

[DataContract(Namespace = ContractNamespaces.Service)]
public class BookAppointmentRequestDto
{
    [DataMember(Order = 1)] public int PatientId { get; set; }
    [DataMember(Order = 2)] public int DoctorId { get; set; }
    [DataMember(Order = 3)] public int AvailabilityId { get; set; }
    [DataMember(Order = 4)] public string? Notes { get; set; }
}

[DataContract(Namespace = ContractNamespaces.Service)]
public class AppointmentDto
{
    [DataMember(Order = 1)] public int Id { get; set; }
    [DataMember(Order = 2)] public int PatientId { get; set; }
    [DataMember(Order = 3)] public string PatientName { get; set; } = string.Empty;
    [DataMember(Order = 4)] public int DoctorId { get; set; }
    [DataMember(Order = 5)] public string DoctorName { get; set; } = string.Empty;
    [DataMember(Order = 6)] public string Department { get; set; } = string.Empty;
    [DataMember(Order = 7)] public int AvailabilityId { get; set; }
    [DataMember(Order = 8)] public string AppointmentDate { get; set; } = string.Empty;
    [DataMember(Order = 9)] public string StartTime { get; set; } = string.Empty;
    [DataMember(Order = 10)] public string EndTime { get; set; } = string.Empty;
    [DataMember(Order = 11)] public string Status { get; set; } = string.Empty;
    [DataMember(Order = 12)] public string? Notes { get; set; }
    [DataMember(Order = 13)] public DateTime CreatedAt { get; set; }
}

[DataContract(Namespace = ContractNamespaces.Service)]
public class NotificationDto
{
    [DataMember(Order = 1)] public int Id { get; set; }
    [DataMember(Order = 2)] public string Channel { get; set; } = string.Empty;
    [DataMember(Order = 3)] public string EventType { get; set; } = string.Empty;
    [DataMember(Order = 4)] public string MessagePayload { get; set; } = string.Empty;
    [DataMember(Order = 5)] public DateTime ReceivedAt { get; set; }
}
