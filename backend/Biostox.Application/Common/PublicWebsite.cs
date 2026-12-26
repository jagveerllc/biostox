using System.Net;

namespace Biostox.Application.Common;

/// <summary>Links from sources and people that Biostox shows and never opens itself.</summary>
public static class PublicWebsite
{
    private static readonly string[] LocalNames = [".local", ".localhost", ".internal"];

    /// <summary>A name on the public web: no credentials, no bare address, no name of a local network.</summary>
    public static bool Is(Uri uri) =>
        (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) && uri.UserInfo.Length == 0
        && uri.HostNameType == UriHostNameType.Dns && uri.Host.TrimEnd('.') is var host && host.Contains('.')
        && !IPAddress.TryParse(host, out _) && !LocalNames.Any(name => host.EndsWith(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The same with https.</summary>
    public static bool IsSecure(string? value) =>
        value is not null && value.Trim() == value && Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && Is(uri);
}
