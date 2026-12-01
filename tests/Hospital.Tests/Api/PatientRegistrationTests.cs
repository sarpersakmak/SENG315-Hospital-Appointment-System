using Hospital.Api.Contracts;
using Hospital.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace Hospital.Tests.Api;

public class PatientRegistrationTests
{
    [Fact]
    public async Task RegisterPatient_PersistsNormalizedPatient()
    {
        var ctx = await ServiceTestContext.CreateAsync();

        var dto = await ctx.Service.RegisterPatientAsync(new PatientRequestDto
        {
            FullName = "  Deniz   Şahin ",
            NationalId = "12345678901",
            Phone = "+90 532 111 22 33",
            Email = "Deniz.Sahin@Example.COM",
        });

        Assert.True(dto.Id > 0);
        Assert.Equal("Deniz Şahin", dto.FullName);
        Assert.Equal("deniz.sahin@example.com", dto.Email);

        await using var db = ctx.NewDb();
        Assert.True(await db.Patients.AnyAsync(p => p.Id == dto.Id && p.NationalId == "12345678901"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("123")]
    [InlineData("1234567890")]   // 10 digits
    [InlineData("123456789012")] // 12 digits
    [InlineData("1234567890A")]
    [InlineData("12345 78901")]
    public async Task RegisterPatient_RejectsNationalIdThatIsNot11Digits(string nationalId)
    {
        var ctx = await ServiceTestContext.CreateAsync();
        var fault = await FaultAssert.ThrowsAsync(ErrorCodes.ValidationError,
            () => ctx.Service.RegisterPatientAsync(ServiceTestContext.ValidPatient(nationalId)));
        Assert.Contains("NationalId", fault.Detail.Message);
    }

    [Theory]
    [InlineData("", "05321112233", "a@b.com", "FullName is required")]
    [InlineData("X1", "05321112233", "a@b.com", "FullName must be")]
    [InlineData("Ali Veli", "", "a@b.com", "Phone is required")]
    [InlineData("Ali Veli", "12ab", "a@b.com", "Phone may contain only digits")]
    [InlineData("Ali Veli", "+90 532 111", "a@b.com", "Phone is not a valid number for Türkiye")]
    [InlineData("Ali Veli", "05321112233", "", "Email is required")]
    [InlineData("Ali Veli", "05321112233", "not-an-email", "Email must be")]
    public async Task RegisterPatient_RejectsMissingOrMalformedFields(string name, string phone, string email, string expected)
    {
        var ctx = await ServiceTestContext.CreateAsync();
        var fault = await FaultAssert.ThrowsAsync(ErrorCodes.ValidationError, () => ctx.Service.RegisterPatientAsync(
            new PatientRequestDto { FullName = name, NationalId = "12345678901", Phone = phone, Email = email }));
        Assert.Contains(expected, fault.Detail.Message);
    }

    [Theory]
    [InlineData("+90 532 111 22 33", "+905321112233")]   // Türkiye, international format
    [InlineData("0532 111 22 33", "+905321112233")]      // no country code -> read as a Turkish number
    [InlineData("+49 1512 3456789", "+4915123456789")]   // Germany
    [InlineData("+44 7400 123456", "+447400123456")]     // United Kingdom
    [InlineData("+1 (201) 555-0123", "+12015550123")]    // United States
    public async Task RegisterPatient_AcceptsValidNumbersOfAnyCountry_AndStoresE164(string input, string stored)
    {
        var ctx = await ServiceTestContext.CreateAsync();
        var request = ServiceTestContext.ValidPatient();
        request.Phone = input;

        var dto = await ctx.Service.RegisterPatientAsync(request);

        Assert.Equal(stored, dto.Phone);
    }

    [Theory]
    [InlineData("+90 532 111 22 3")]     // 9 digits: Turkish numbers have 10
    [InlineData("+90 532 111 22 333")]   // 11 digits
    [InlineData("+44 7400 12")]          // too short for the UK
    [InlineData("+999 123456789")]       // calling code that does not exist
    public async Task RegisterPatient_RejectsNumbersThatBreakTheCountryNumberingPlan(string input)
    {
        var ctx = await ServiceTestContext.CreateAsync();
        var request = ServiceTestContext.ValidPatient();
        request.Phone = input;

        var fault = await FaultAssert.ThrowsAsync(ErrorCodes.ValidationError, () => ctx.Service.RegisterPatientAsync(request));
        Assert.Contains("Phone", fault.Detail.Message);
    }

    [Fact]
    public async Task RegisterPatient_ReportsAllValidationErrorsAtOnce()
    {
        var ctx = await ServiceTestContext.CreateAsync();
        var fault = await FaultAssert.ThrowsAsync(ErrorCodes.ValidationError,
            () => ctx.Service.RegisterPatientAsync(new PatientRequestDto()));
        foreach (var field in new[] { "FullName", "NationalId", "Phone", "Email" })
            Assert.Contains(field, fault.Detail.Message);
    }

    [Fact]
    public async Task RegisterPatient_RejectsNullRequest()
    {
        var ctx = await ServiceTestContext.CreateAsync();
        await FaultAssert.ThrowsAsync(ErrorCodes.ValidationError, () => ctx.Service.RegisterPatientAsync(null!));
    }

    [Fact]
    public async Task RegisterPatient_RejectsDuplicateNationalId()
    {
        var ctx = await ServiceTestContext.CreateAsync();
        await ctx.RegisterAsync("55555555555");

        await FaultAssert.ThrowsAsync(ErrorCodes.DuplicateNationalId, () => ctx.RegisterAsync("55555555555"));

        await using var db = ctx.NewDb();
        Assert.Equal(1, await db.Patients.CountAsync(p => p.NationalId == "55555555555"));
    }

    [Fact]
    public async Task GetPatientByNationalId_FindsPatient_OrFaults()
    {
        var ctx = await ServiceTestContext.CreateAsync();
        var registered = await ctx.RegisterAsync("11111111111");

        var found = await ctx.Service.GetPatientByNationalIdAsync("11111111111");
        Assert.Equal(registered.Id, found.Id);

        await FaultAssert.ThrowsAsync(ErrorCodes.PatientNotFound, () => ctx.Service.GetPatientByNationalIdAsync("99999999999"));
        await FaultAssert.ThrowsAsync(ErrorCodes.ValidationError, () => ctx.Service.GetPatientByNationalIdAsync("abc"));
    }
}
