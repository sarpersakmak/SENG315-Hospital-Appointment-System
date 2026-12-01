using CoreWCF;
using Hospital.Api.Contracts;

namespace Hospital.Api.Services;

/// <summary>
/// Factory for typed SOAP faults. Client errors (bad input, missing records, business-rule
/// conflicts) are Sender faults ("soap:Client"); unexpected failures are Receiver faults
/// ("soap:Server") with a generic message, so no stack trace ever leaves the server.
/// </summary>
public static class HospitalFaults
{
    public static FaultException<HospitalFault> Validation(string message) =>
        Create(ErrorCodes.ValidationError, message);

    public static FaultException<HospitalFault> NotFound(string errorCode, string message) =>
        Create(errorCode, message);

    public static FaultException<HospitalFault> Conflict(string errorCode, string message) =>
        Create(errorCode, message);

    public static FaultException<HospitalFault> Internal(string operation) =>
        Create(ErrorCodes.InternalError,
            "The hospital service could not complete the request due to an internal error. Please try again later.",
            operation, isSenderFault: false);

    public static FaultException<HospitalFault> Create(
        string errorCode, string message, string operation = "", bool isSenderFault = true)
    {
        var detail = new HospitalFault
        {
            ErrorCode = errorCode,
            Message = message,
            Operation = operation,
            Timestamp = DateTime.UtcNow,
        };
        var code = isSenderFault
            ? FaultCode.CreateSenderFaultCode(errorCode, ContractNamespaces.Service)
            : FaultCode.CreateReceiverFaultCode(errorCode, ContractNamespaces.Service);
        // Explicit culture: otherwise faultstring's xml:lang follows the server OS culture.
        var reason = new FaultReason(new FaultReasonText(message, "en-US"));
        return new FaultException<HospitalFault>(detail, reason, code);
    }
}
