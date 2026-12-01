using System.Globalization;
using System.Text.RegularExpressions;
using Hospital.Api.Contracts;
using PhoneNumbers;

namespace Hospital.Api.Services;

public sealed record PatientInput(string FullName, string NationalId, string Phone, string Email);

public sealed record BookingInput(int PatientId, int DoctorId, int AvailabilityId, string? Notes);

/// <summary>
/// Server-side input validation. All problems in a request are collected and reported together
/// in one VALIDATION_ERROR fault, so the user can fix the whole form at once.
/// </summary>
public static partial class RequestValidator
{
    public const int MaxNotesLength = 500;

    [GeneratedRegex(@"^\d{11}$")]
    private static partial Regex NationalIdRegex();

    // Letters (incl. Turkish ç, ğ, ı, ö, ş, ü), spaces, apostrophes, dots and hyphens.
    [GeneratedRegex(@"^[\p{L}\p{M}][\p{L}\p{M} .'\-]*[\p{L}\p{M}.]$")]
    private static partial Regex FullNameRegex();

    [GeneratedRegex(@"^\+?[0-9 ()\-]+$")]
    private static partial Regex PhoneRegex();

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]{2,}$")]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    public static bool IsValidNationalId(string? value) => value is not null && NationalIdRegex().IsMatch(value);

    /// <summary>Numbers without a "+country code" are read as Turkish numbers (e.g. 0532 111 22 33).</summary>
    public const string DefaultPhoneRegion = "TR";

    private static readonly PhoneNumberUtil PhoneUtil = PhoneNumberUtil.GetInstance();

    /// <summary>
    /// Validates a phone number against the numbering plan of its country (Google libphonenumber:
    /// calling code, number length and number ranges) and returns it in E.164 form, e.g. +905321112233.
    /// </summary>
    public static bool TryNormalizePhone(string input, out string e164, out string error)
    {
        e164 = string.Empty;
        error = string.Empty;

        if (input.Length > 25 || !PhoneRegex().IsMatch(input))
        {
            error = "Phone may contain only digits, spaces, ( ) - and a leading +, e.g. +90 532 111 22 33.";
            return false;
        }

        PhoneNumber number;
        try
        {
            number = PhoneUtil.Parse(input, DefaultPhoneRegion);
        }
        catch (NumberParseException)
        {
            error = "Phone must be a valid number with its country code, e.g. +90 532 111 22 33.";
            return false;
        }

        if (!PhoneUtil.IsValidNumber(number))
        {
            var region = PhoneUtil.GetRegionCodeForCountryCode(number.CountryCode);
            var example = PhoneUtil.GetExampleNumberForType(region, PhoneNumberType.MOBILE)
                          ?? PhoneUtil.GetExampleNumber(region);
            var hint = example is null
                ? string.Empty
                : $" Example: {PhoneUtil.Format(example, PhoneNumberFormat.INTERNATIONAL)} " +
                  $"({example.NationalNumber.ToString(CultureInfo.InvariantCulture).Length} digits after +{number.CountryCode}).";
            error = $"Phone is not a valid number for {CountryName(region)} (+{number.CountryCode}).{hint}";
            return false;
        }

        e164 = PhoneUtil.Format(number, PhoneNumberFormat.E164);
        return true;
    }

    private static string CountryName(string region)
    {
        try { return new RegionInfo(region).EnglishName; }
        catch (ArgumentException) { return region; }
    }

    public static PatientInput ValidatePatient(PatientRequestDto? patient)
    {
        if (patient is null) throw HospitalFaults.Validation("Patient data is required.");

        var errors = new List<string>();

        var fullName = WhitespaceRegex().Replace(patient.FullName ?? string.Empty, " ").Trim();
        if (fullName.Length == 0)
            errors.Add("FullName is required.");
        else if (fullName.Length is < 3 or > 100 || !FullNameRegex().IsMatch(fullName))
            errors.Add("FullName must be 3-100 characters and contain only letters, spaces, apostrophes, dots or hyphens.");

        var nationalId = (patient.NationalId ?? string.Empty).Trim();
        if (nationalId.Length == 0)
            errors.Add("NationalId is required.");
        else if (!IsValidNationalId(nationalId))
            errors.Add("NationalId must be exactly 11 numeric digits.");

        var phone = (patient.Phone ?? string.Empty).Trim();
        if (phone.Length == 0)
            errors.Add("Phone is required.");
        else if (!TryNormalizePhone(phone, out var e164, out var phoneError))
            errors.Add(phoneError);
        else
            phone = e164;

        var email = (patient.Email ?? string.Empty).Trim().ToLowerInvariant();
        if (email.Length == 0)
            errors.Add("Email is required.");
        else if (email.Length > 150 || !EmailRegex().IsMatch(email))
            errors.Add("Email must be a valid e-mail address, e.g. name@example.com.");

        if (errors.Count > 0) throw HospitalFaults.Validation(string.Join(" ", errors));
        return new PatientInput(fullName, nationalId, phone, email);
    }

    public static string ValidateNationalId(string? nationalId)
    {
        var value = (nationalId ?? string.Empty).Trim();
        if (!IsValidNationalId(value))
            throw HospitalFaults.Validation("NationalId must be exactly 11 numeric digits.");
        return value;
    }

    public static void ValidateId(int id, string parameterName)
    {
        if (id <= 0) throw HospitalFaults.Validation($"{parameterName} must be a positive integer.");
    }

    public static BookingInput ValidateBooking(BookAppointmentRequestDto? request)
    {
        if (request is null) throw HospitalFaults.Validation("Booking request is required.");

        var errors = new List<string>();
        if (request.PatientId <= 0) errors.Add("PatientId must be a positive integer.");
        if (request.DoctorId <= 0) errors.Add("DoctorId must be a positive integer.");
        if (request.AvailabilityId <= 0) errors.Add("AvailabilityId must be a positive integer.");

        var notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        if (notes is { Length: > MaxNotesLength })
            errors.Add($"Notes cannot exceed {MaxNotesLength} characters.");

        if (errors.Count > 0) throw HospitalFaults.Validation(string.Join(" ", errors));
        return new BookingInput(request.PatientId, request.DoctorId, request.AvailabilityId, notes);
    }
}
