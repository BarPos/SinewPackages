using BarPos.Sinew.Sdk;

namespace SinewPlugins.Common;

/// <summary>
/// A connection written as a URL, <c>scheme://user:password@host:port/database?option=value</c>, or as the
/// database's own key=value text after the scheme, <c>scheme:Server=…;Database=…</c>.
/// </summary>
public sealed class ConnectionUrl
{
    private const string ParserScheme = "sinewdb";

    static ConnectionUrl()
    {
        // a scheme with an authority (user@host:port) and no default port, so a port is only set when written
        if (!UriParser.IsKnownScheme(ParserScheme))
        {
            UriParser.Register(new GenericUriParser(GenericUriParserOptions.Default), ParserScheme, -1);
        }
    }

    public string Scheme { get; private init; } = "";

    /// <summary>The key=value text after <c>scheme:</c>, when the connection is not a URL.</summary>
    public string? KeyValues { get; private init; }

    public string Host { get; private init; } = "";

    public int? Port { get; private init; }

    public string? User { get; private init; }

    public string? Password { get; private init; }

    /// <summary>The path after the host, without the leading slash: usually the database name.</summary>
    public string Database { get; private init; } = "";

    public IReadOnlyList<KeyValuePair<string, string>> Options { get; private init; } = [];

    public static ConnectionUrl Parse(string connection, string example)
    {
        string text = connection.Trim();
        int colon = text.IndexOf(':', StringComparison.Ordinal);
        if (colon < 1)
        {
            throw new SinewPluginException($"a connection starts with its scheme, as in {example}");
        }

        string scheme = text[..colon].ToLowerInvariant();
        string rest = text[(colon + 1)..];
        if (!rest.StartsWith("//", StringComparison.Ordinal))
        {
            return new ConnectionUrl { Scheme = scheme, KeyValues = rest };
        }

        if (!Uri.TryCreate(ParserScheme + text[colon..], UriKind.Absolute, out var uri) || uri.Host.Length == 0)
        {
            throw new SinewPluginException($"this connection is not a valid address; write it as {example}");
        }

        string? user = null;
        string? password = null;
        if (uri.UserInfo.Length > 0)
        {
            string[] parts = uri.UserInfo.Split(':', 2);
            user = Uri.UnescapeDataString(parts[0]);
            password = parts.Length == 2 ? Uri.UnescapeDataString(parts[1]) : null;
        }

        var options = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2))
            .Select(kv => KeyValuePair.Create(Uri.UnescapeDataString(kv[0]), kv.Length == 2 ? Uri.UnescapeDataString(kv[1]) : "true"))
            .ToList();
        return new ConnectionUrl
        {
            Scheme = scheme,
            Host = uri.Host,
            Port = uri.IsDefaultPort || uri.Port <= 0 ? null : uri.Port,
            User = user,
            Password = password,
            Database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')),
            Options = options,
        };
    }
}
