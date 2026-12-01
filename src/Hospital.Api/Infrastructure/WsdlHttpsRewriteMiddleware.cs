using System.Text;

namespace Hospital.Api.Infrastructure;

/// <summary>
/// Render/Railway terminate TLS at their proxy and forward plain HTTP to the container. CoreWCF
/// builds WSDL addresses from the incoming request, so it would advertise <c>http://</c> URLs
/// that SoapUI then fails to call. Changing <c>Request.Scheme</c> instead is not an option:
/// CoreWCF matches endpoints by scheme and would answer 404. So this middleware rewrites only the
/// WSDL/XSD documents when the proxy says the client used https.
/// </summary>
public sealed class WsdlHttpsRewriteMiddleware(RequestDelegate next, string servicePath)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        var forwardedProto = request.Headers["X-Forwarded-Proto"].ToString().Split(',')[0].Trim();

        var isHttpsMetadataRequest = HttpMethods.IsGet(request.Method)
            && request.Path.StartsWithSegments(servicePath, StringComparison.OrdinalIgnoreCase)
            && request.QueryString.HasValue
            && forwardedProto.Equals("https", StringComparison.OrdinalIgnoreCase);

        if (!isHttpsMetadataRequest)
        {
            await next(context);
            return;
        }

        var originalBody = context.Response.Body;
        await using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        try
        {
            await next(context);
        }
        finally
        {
            context.Response.Body = originalBody;
        }

        var host = request.Host.Value;
        var document = Encoding.UTF8.GetString(buffer.ToArray())
            .Replace($"http://{host}/", $"https://{host}/", StringComparison.OrdinalIgnoreCase);
        var bytes = Encoding.UTF8.GetBytes(document);

        if (!context.Response.HasStarted) context.Response.ContentLength = bytes.Length;
        await originalBody.WriteAsync(bytes);
    }
}
