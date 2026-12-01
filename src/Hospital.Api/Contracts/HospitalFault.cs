using System.Runtime.Serialization;

namespace Hospital.Api.Contracts;

/// <summary>Typed SOAP fault detail. <c>faultstring</c> carries the human-readable message; this adds a machine-readable code.</summary>
[DataContract(Namespace = ContractNamespaces.Service)]
public class HospitalFault
{
    [DataMember(Order = 1)] public string ErrorCode { get; set; } = string.Empty;
    [DataMember(Order = 2)] public string Message { get; set; } = string.Empty;
    [DataMember(Order = 3)] public string Operation { get; set; } = string.Empty;
    [DataMember(Order = 4)] public DateTime Timestamp { get; set; } = DateTime.UtcNow;
}

public static class ErrorCodes
{
    public const string ValidationError = "VALIDATION_ERROR";
    public const string DuplicateNationalId = "DUPLICATE_NATIONAL_ID";
    public const string PatientNotFound = "PATIENT_NOT_FOUND";
    public const string DoctorNotFound = "DOCTOR_NOT_FOUND";
    public const string SlotNotFound = "SLOT_NOT_FOUND";
    public const string SlotDoctorMismatch = "SLOT_DOCTOR_MISMATCH";
    public const string SlotInPast = "SLOT_IN_PAST";
    public const string SlotAlreadyBooked = "SLOT_ALREADY_BOOKED";
    public const string PatientTimeConflict = "PATIENT_TIME_CONFLICT";
    public const string AppointmentNotFound = "APPOINTMENT_NOT_FOUND";
    public const string AppointmentAlreadyCancelled = "APPOINTMENT_ALREADY_CANCELLED";
    public const string InternalError = "INTERNAL_ERROR";
}
