using CoreWCF;

namespace Hospital.Api.Contracts;

public static class ContractNamespaces
{
    /// <summary>XML namespace of the service contract and all data contracts.</summary>
    public const string Service = "http://seng315.group1/hospital";
}

/// <summary>
/// SOAP 1.1 contract for the Hospital Appointment Service (document/literal, BasicHttpBinding).
/// Task-returning methods map to operations without the "Async" suffix, e.g. SOAPAction
/// <c>"http://seng315.group1/hospital/IHospitalService/BookAppointment"</c>.
/// Every operation declares <see cref="HospitalFault"/> so clients see typed faults in the WSDL.
/// </summary>
[ServiceContract(Namespace = ContractNamespaces.Service, Name = "IHospitalService")]
public interface IHospitalService
{
    [OperationContract]
    [FaultContract(typeof(HospitalFault))]
    Task<PatientDto> RegisterPatientAsync(PatientRequestDto patient);

    [OperationContract]
    [FaultContract(typeof(HospitalFault))]
    Task<PatientDto> GetPatientByNationalIdAsync(string nationalId);

    [OperationContract]
    [FaultContract(typeof(HospitalFault))]
    Task<List<DoctorDto>> GetAllDoctorsAsync();

    [OperationContract]
    [FaultContract(typeof(HospitalFault))]
    Task<List<DoctorAvailabilityDto>> GetAvailableSlotsAsync(int doctorId);

    [OperationContract]
    [FaultContract(typeof(HospitalFault))]
    Task<AppointmentDto> BookAppointmentAsync(BookAppointmentRequestDto request);

    [OperationContract]
    [FaultContract(typeof(HospitalFault))]
    Task<AppointmentDto> CancelAppointmentAsync(int appointmentId);

    [OperationContract]
    [FaultContract(typeof(HospitalFault))]
    Task<List<AppointmentDto>> GetPatientAppointmentsAsync(string nationalId);

    [OperationContract]
    [FaultContract(typeof(HospitalFault))]
    Task<List<NotificationDto>> GetRecentNotificationsAsync(int count);
}
