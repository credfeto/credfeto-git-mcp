using System;
using Credfeto.Git.Mcp.Models;

namespace Credfeto.Git.Mcp.Remote;

// Splits a remote URL (scheme://[user@]host[:port]/path, scp-style [user@]host:path, or a local path) into host, owner
// and repository name. User info, ports and the URL itself are never part of the answer, so a token in the URL
// cannot leak
public static class OriginUrl
{
    private const string GIT_SUFFIX = ".git";
    private const string SCHEME_SEPARATOR = "://";

    private static readonly char[] Separators = ['/', '\\'];

    public static OriginResponse? Parse(string? url)
    {
        string text = url?.Trim() ?? string.Empty;

        if (text.Length == 0)
        {
            return null;
        }

        if (text.Contains(value: SCHEME_SEPARATOR, comparisonType: StringComparison.Ordinal))
        {
            return FromUri(text);
        }

        int colon = text.IndexOf(value: ':', comparisonType: StringComparison.Ordinal);
        int slash = text.IndexOfAny(Separators);

        // A colon before any slash marks scp-style host:path; a single letter before it is a Windows drive
        return colon > 1 && (slash < 0 || colon < slash)
            ? FromScp(text: text, colon: colon)
            : FromPath(host: null, path: text);
    }

    private static OriginResponse? FromUri(string text)
    {
        if (!Uri.TryCreate(uriString: text, uriKind: UriKind.Absolute, result: out Uri? uri))
        {
            return null;
        }

        string? host = uri.IsFile || string.IsNullOrEmpty(uri.Host) ? null : uri.Host;

        return FromPath(host: host, path: Uri.UnescapeDataString(uri.AbsolutePath));
    }

    private static OriginResponse? FromScp(string text, int colon)
    {
        string authority = text[..colon];
        string host = authority[(authority.LastIndexOf(value: '@', comparisonType: StringComparison.Ordinal) + 1)..];

        return FromPath(host: host.Length == 0 ? null : host, path: text[(colon + 1)..]);
    }

    private static OriginResponse? FromPath(string? host, string path)
    {
        string[] parts = path.Split(separator: Separators, options: StringSplitOptions.RemoveEmptyEntries);

        if (parts.Length == 0)
        {
            return null;
        }

        string repository = parts[^1].EndsWith(value: GIT_SUFFIX, comparisonType: StringComparison.Ordinal)
            ? parts[^1][..^GIT_SUFFIX.Length]
            : parts[^1];

        // A local path's folders say where the repository is on disk, not who owns it
        string? owner = host is null || parts.Length == 1 ? null : string.Join(separator: '/', value: parts[..^1]);

        return repository.Length == 0 ? null : new(Host: host, Owner: owner, Repository: repository);
    }
}
