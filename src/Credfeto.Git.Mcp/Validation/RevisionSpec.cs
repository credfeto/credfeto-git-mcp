using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using Credfeto.Git.Mcp.Validation.Exceptions;

namespace Credfeto.Git.Mcp.Validation;

// The only revisions a caller may name: HEAD, HEAD~N (N from 1 to 100), a hex commit sha of 7 to 40 characters, or a
// ref name that passes GitRefName. Everything else (ranges, reflog and other revision syntax, options) is refused in
// process, before git runs
public static class RevisionSpec
{
    public const string HEAD = "HEAD";
    public const int MAXIMUM_ANCESTOR = 100;

    private const string ANCESTOR_PREFIX = "HEAD~";
    private const int MINIMUM_SHA_LENGTH = 7;
    private const int MAXIMUM_SHA_LENGTH = 40;

    public static bool IsValid([NotNullWhen(true)] string? revision)
    {
        return revision is not null && (IsAncestor(revision) || IsSha(revision) || GitRefName.IsValid(revision));
    }

    public static string Validate(string? revision)
    {
        return IsValid(revision) ? revision : throw new InvalidRevisionException();
    }

    private static bool IsAncestor(string revision)
    {
        if (!revision.StartsWith(value: ANCESTOR_PREFIX, comparisonType: StringComparison.Ordinal))
        {
            return false;
        }

        string count = revision[ANCESTOR_PREFIX.Length..];

        // Digits only, without a leading zero, so there is one spelling of each N
        return count is not ['0', ..]
            && int.TryParse(s: count, style: NumberStyles.None, provider: CultureInfo.InvariantCulture, out int n)
            && n is >= 1 and <= MAXIMUM_ANCESTOR;
    }

    private static bool IsSha(string revision)
    {
        return revision.Length is >= MINIMUM_SHA_LENGTH and <= MAXIMUM_SHA_LENGTH && revision.All(char.IsAsciiHexDigit);
    }
}
