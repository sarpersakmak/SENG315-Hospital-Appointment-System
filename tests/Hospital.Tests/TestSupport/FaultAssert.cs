using CoreWCF;
using Hospital.Api.Contracts;

namespace Hospital.Tests.TestSupport;

public static class FaultAssert
{
    /// <summary>Asserts that the call fails with a typed SOAP fault carrying <paramref name="expectedCode"/>.</summary>
    public static async Task<FaultException<HospitalFault>> ThrowsAsync(string expectedCode, Func<Task> call)
    {
        var fault = await Assert.ThrowsAsync<FaultException<HospitalFault>>(call);
        Assert.Equal(expectedCode, fault.Detail.ErrorCode);
        Assert.False(string.IsNullOrWhiteSpace(fault.Detail.Message));
        Assert.False(string.IsNullOrWhiteSpace(fault.Detail.Operation));
        return fault;
    }
}
