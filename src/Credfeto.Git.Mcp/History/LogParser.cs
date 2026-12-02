using System;
using System.Collections.Generic;
using System.Linq;
using Credfeto.Git.Mcp.Models;

namespace Credfeto.Git.Mcp.History;

// Reads git log -z with FORMAT or SIGNED_FORMAT: commits end in NUL, fields are split by the unit separator, and the
// subject is last
public static class LogParser
{
    public const string FORMAT = "--format=%H%x1f%an%x1f%aI%x1f%s";
    public const string SIGNED_FORMAT = "--format=%H%x1f%an%x1f%aI%x1f%G?%x1f%s";

    private const int FIELDS = 4;
    private const int SIGNED_FIELDS = 5;

    private static readonly char[] UnitSeparator = ['\u001f'];

    public static string FormatArgument(bool signatures)
    {
        return signatures ? SIGNED_FORMAT : FORMAT;
    }

    public static IReadOnlyList<LogCommit> Parse(string output, bool signatures)
    {
        int count = signatures ? SIGNED_FIELDS : FIELDS;

        return
        [
            .. output
                .Split(separator: '\0', options: StringSplitOptions.RemoveEmptyEntries)
                .Select(record => record.Split(separator: UnitSeparator, count: count))
                .Where(fields => fields.Length == count)
                .Select(fields => new LogCommit(
                    Sha: fields[0],
                    Author: fields[1],
                    Date: fields[2],
                    Signature: signatures ? fields[3] : null,
                    Subject: fields[count - 1]
                )),
        ];
    }
}
