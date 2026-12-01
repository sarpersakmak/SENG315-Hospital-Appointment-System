using System.Net;
using System.Text;
using System.Xml.Linq;
using Hospital.Messaging;
using Hospital.Messaging.Events;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Moq;
using StackExchange.Redis;

namespace Hospital.Tests.Integration;

/// <summary>
/// Hosts the real ASP.NET Core + CoreWCF pipeline in memory (EF Core InMemory database, Redis mocked)
/// and talks to it with raw SOAP 1.1 XML, exactly like the frontend and SoapUI do.
/// </summary>
public sealed class HospitalApiFactory : WebApplicationFactory<Program>
{
    public Mock<IAppointmentEventPublisher> Publisher { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // No connection string in the "Testing" environment -> EF Core InMemory provider.
        builder.UseEnvironment("Testing");
        // TestServer has no listening address; CoreWCF needs one to build the endpoint address.
        builder.UseSetting("Soap:BaseAddress", "http://localhost");
        builder.ConfigureTestServices(services =>
        {
            Publisher.Setup(p => p.PublishAsync(It.IsAny<AppointmentEvent>())).ReturnsAsync(true);
            services.RemoveAll<IAppointmentEventPublisher>();
            services.AddSingleton(Publisher.Object);

            services.RemoveAll<IConnectionMultiplexer>();
            services.AddSingleton(Mock.Of<IConnectionMultiplexer>());
            var worker = services.Single(d =>
                d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(RedisNotificationWorker));
            services.Remove(worker);
        });
    }
}

public class SoapEndpointTests(HospitalApiFactory factory) : IClassFixture<HospitalApiFactory>
{
    private const string Ns = "http://seng315.group1/hospital";
    private static readonly XNamespace SoapNs = "http://schemas.xmlsoap.org/soap/envelope/";
    private static readonly XNamespace H = Ns;

    private async Task<(HttpStatusCode Status, XDocument Body)> PostSoapAsync(string operation, string innerXml = "")
    {
        var envelope = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <soap:Envelope xmlns:soap="http://schemas.xmlsoap.org/soap/envelope/">
              <soap:Body><{operation} xmlns="{Ns}">{innerXml}</{operation}></soap:Body>
            </soap:Envelope>
            """;
        using var request = new HttpRequestMessage(HttpMethod.Post, "/HospitalService.svc")
        {
            Content = new StringContent(envelope, Encoding.UTF8, "text/xml"),
        };
        request.Headers.Add("SOAPAction", $"\"{Ns}/IHospitalService/{operation}\"");

        var response = await factory.CreateClient().SendAsync(request);
        return (response.StatusCode, XDocument.Parse(await response.Content.ReadAsStringAsync()));
    }

    [Fact]
    public async Task Wsdl_IsPublished_WithAllOperations()
    {
        var wsdl = await factory.CreateClient().GetStringAsync("/HospitalService.svc?singleWsdl");

        Assert.Contains("wsdl:definitions", wsdl);
        foreach (var op in new[] { "RegisterPatient", "GetPatientByNationalId", "GetAllDoctors", "GetAvailableSlots",
                                   "BookAppointment", "CancelAppointment", "GetPatientAppointments", "GetRecentNotifications" })
            Assert.Contains($"soapAction=\"{Ns}/IHospitalService/{op}\"", wsdl);
        Assert.Contains("HospitalFault", wsdl);
    }

    [Fact]
    public async Task Wsdl_AdvertisesHttps_WhenBehindTlsTerminatingProxy()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("http://hospital-api.onrender.com"), // the Host header Render forwards
        });
        using var request = new HttpRequestMessage(HttpMethod.Get, "/HospitalService.svc?wsdl");
        request.Headers.Add("X-Forwarded-Proto", "https");

        var wsdl = await (await client.SendAsync(request)).Content.ReadAsStringAsync();

        Assert.Contains("https://hospital-api.onrender.com/HospitalService.svc", wsdl);
        Assert.DoesNotContain("http://hospital-api.onrender.com", wsdl);
    }

    [Fact]
    public async Task GetAllDoctors_ReturnsSoapEnvelopeWithSeededDoctors()
    {
        var (status, body) = await PostSoapAsync("GetAllDoctors");

        Assert.Equal(HttpStatusCode.OK, status);
        var doctors = body.Descendants(H + "DoctorDto").ToList();
        Assert.True(doctors.Count >= 4);
        Assert.Contains(doctors, d => (string?)d.Element(H + "Department") == "Neurology");
    }

    [Fact]
    public async Task InvalidRegistration_ReturnsSoapFault_WithTypedDetail_AndNoStackTrace()
    {
        var (status, body) = await PostSoapAsync("RegisterPatient",
            "<patient><FullName>Ali Veli</FullName><NationalId>123</NationalId><Phone>05321112233</Phone><Email>ali@example.com</Email></patient>");

        Assert.Equal(HttpStatusCode.InternalServerError, status); // SOAP 1.1 transports faults as HTTP 500
        var fault = body.Descendants(SoapNs + "Fault").Single();
        Assert.Contains("NationalId must be exactly 11 numeric digits", (string?)fault.Element("faultstring"));
        Assert.Equal("VALIDATION_ERROR", (string?)fault.Descendants(H + "ErrorCode").Single());
        Assert.Equal("RegisterPatient", (string?)fault.Descendants(H + "Operation").Single());
        Assert.DoesNotContain("   at ", body.ToString()); // no .NET stack trace
    }

    [Fact]
    public async Task EndToEnd_RegisterBookAndDoubleBook_OverHttp()
    {
        var nationalId = Random.Shared.NextInt64(10_000_000_000, 99_999_999_999).ToString();
        var (_, registered) = await PostSoapAsync("RegisterPatient",
            $"<patient><FullName>Zeynep Kılıç</FullName><NationalId>{nationalId}</NationalId><Phone>05321112233</Phone><Email>z@example.com</Email></patient>");
        var patientId = (int)registered.Descendants(H + "Id").First();
        Assert.Equal("Zeynep Kılıç", (string?)registered.Descendants(H + "FullName").First());

        var (_, slots) = await PostSoapAsync("GetAvailableSlots", "<doctorId>3</doctorId>");
        var freeSlotId = slots.Descendants(H + "DoctorAvailabilityDto")
            .First(s => (string?)s.Element(H + "IsBooked") == "false")
            .Element(H + "Id")!.Value;
        var booking = $"<request><PatientId>{patientId}</PatientId><DoctorId>3</DoctorId><AvailabilityId>{freeSlotId}</AvailabilityId><Notes>Migraine</Notes></request>";

        var (okStatus, confirmed) = await PostSoapAsync("BookAppointment", booking);
        Assert.Equal(HttpStatusCode.OK, okStatus);
        Assert.Equal("Confirmed", (string?)confirmed.Descendants(H + "Status").Single());

        var (faultStatus, rejected) = await PostSoapAsync("BookAppointment", booking);
        Assert.Equal(HttpStatusCode.InternalServerError, faultStatus);
        Assert.Equal("SLOT_ALREADY_BOOKED", (string?)rejected.Descendants(H + "ErrorCode").Single());

        factory.Publisher.Verify(p => p.PublishAsync(It.Is<AppointmentEvent>(e =>
            e.EventType == AppointmentEventTypes.Confirmed && e.PatientName == "Zeynep Kılıç")), Times.Once);
    }

    [Fact]
    public async Task CorsPreflight_AllowsSoapPostFromAnyOrigin()
    {
        using var request = new HttpRequestMessage(HttpMethod.Options, "/HospitalService.svc");
        request.Headers.Add("Origin", "https://hospital-group1.netlify.app");
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "content-type,soapaction");

        var response = await factory.CreateClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("*", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Contains("soapaction", response.Headers.GetValues("Access-Control-Allow-Headers").Single());
    }
}
