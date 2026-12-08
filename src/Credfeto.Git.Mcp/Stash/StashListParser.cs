using System;
using System.Collections.Generic;
using Credfeto.Git.Mcp.Models;

namespace Credfeto.Git.Mcp.Stash;

// Reads git stash list -z with FORMAT: one "<sha>\u001f<reflog subject>\0" record an entry, newest first, so an entry's
// index is its position. git writes the subject as "WIP on <branch>: <short sha> <subject>" for an entry saved without
// a message and "On <branch>: <message>" for one saved with a message, "(no branch)" standing in for a detached HEAD
public static class StashListParser
{
    public const string FORMAT = "--format=%H%x1f%gs";

    private const string WITHOUT_MESSAGE = "WIP on ";
    private const string WITH_MESSAGE = "On ";
    private const string BRANCH_END = ": ";
    private const string DETACHED = "(no branch)";

    public static IReadOnlyList<StashEntry> Parse(string output)
    {
        List<StashEntry> entries = [];

        foreach (string record in output.Split(separator: '\0', options: StringSplitOptions.RemoveEmptyEntries))
        {
            string[] fields = record.Split(separator: '\u001f', count: 2);

            if (fields.Length != 2)
            {
                // Not a record written with FORMAT, such as the newline git can leave between records
                continue;
            }

            (string? branch, string message) = Describe(fields[1]);
            entries.Add(new(Index: entries.Count, Sha: fields[0].Trim(), Branch: branch, Message: message));
        }

        return entries;
    }

    // A branch name cannot contain ':', so the first ": " ends it. A subject in any other shape is kept whole
    private static (string? Branch, string Message) Describe(string subject)
    {
        string? rest = After(text: subject, prefix: WITHOUT_MESSAGE) ?? After(text: subject, prefix: WITH_MESSAGE);
        int end = rest?.IndexOf(value: BRANCH_END, comparisonType: StringComparison.Ordinal) ?? -1;

        if (rest is null || end <= 0)
        {
            return (null, subject);
        }

        string branch = rest[..end];
        string message = rest[(end + BRANCH_END.Length)..];

        return StringComparer.Ordinal.Equals(x: branch, y: DETACHED) ? (null, message) : (branch, message);
    }

    private static string? After(string text, string prefix)
    {
        return text.StartsWith(value: prefix, comparisonType: StringComparison.Ordinal) ? text[prefix.Length..] : null;
    }
}
