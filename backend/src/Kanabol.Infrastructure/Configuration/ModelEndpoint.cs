namespace Kanabol.Infrastructure.Configuration;

/// <summary>Where a model's key may be sent: the address rule shared by every provider's settings.</summary>
public static class ModelEndpoint
{
    /// <summary>
    /// An https address, or an http one on this machine (localhost, 127.0.0.0/8, ::1): the key goes in a header, so
    /// in clear text it only goes where it doesn't leave the machine, such as a stand-in for the provider or a
    /// local model.
    /// </summary>
    public static bool IsAllowed(string? endpoint) =>
        Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback));
}
