using StackExchange.Redis;

namespace Hospital.Messaging;

/// <summary>
/// Builds StackExchange.Redis options from either a URL (<c>redis://</c> / <c>rediss://</c>, as
/// Upstash and Render provide) or a native configuration string (<c>localhost:6379,password=...</c>).
/// </summary>
public static class RedisConnectionFactory
{
    public const string LocalDefault = "localhost:6380";

    public static ConfigurationOptions CreateOptions(string? value)
    {
        value = string.IsNullOrWhiteSpace(value) ? LocalDefault : value.Trim();

        ConfigurationOptions options;
        if (value.StartsWith("redis://", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("rediss://", StringComparison.OrdinalIgnoreCase))
        {
            var uri = new Uri(value);
            options = new ConfigurationOptions
            {
                Ssl = uri.Scheme.Equals("rediss", StringComparison.OrdinalIgnoreCase),
            };
            options.EndPoints.Add(uri.Host, uri.Port > 0 ? uri.Port : 6379);

            if (!string.IsNullOrEmpty(uri.UserInfo))
            {
                var parts = uri.UserInfo.Split(':', 2);
                if (parts.Length == 2)
                {
                    if (!string.IsNullOrEmpty(parts[0])) options.User = Uri.UnescapeDataString(parts[0]);
                    options.Password = Uri.UnescapeDataString(parts[1]);
                }
                else
                {
                    options.Password = Uri.UnescapeDataString(parts[0]);
                }
            }

            if (options.Ssl) options.SslHost = uri.Host;
            if (int.TryParse(uri.AbsolutePath.Trim('/'), out var database)) options.DefaultDatabase = database;
        }
        else
        {
            options = ConfigurationOptions.Parse(value);
        }

        // Start even if Redis is down; the multiplexer reconnects (and re-subscribes) in the background.
        options.AbortOnConnectFail = false;
        options.ConnectTimeout = 5000;
        options.ConnectRetry = 3;
        return options;
    }
}
