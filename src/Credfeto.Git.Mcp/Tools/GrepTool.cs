using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Json;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Tools.Exceptions;
using Credfeto.Git.Mcp.Validation;

namespace Credfeto.Git.Mcp.Tools;

public sealed class GrepTool : GitTool
{
    public const string FULL_LIST_FILE = "grep.txt";
    public const string FILES = "files";
    public const string LINES = "lines";
    public const int MAXIMUM_PATHS = 200;
    public const string EMPTY_PATTERN = "The pattern must not be empty";
    public const string INVALID_PATTERN = "The pattern must not contain newlines or other control characters";

    // Every option whose default a git config setting could change is given explicitly, so the output is always in
    // the shape parsed below: no colour or column, names from the repository root, binary files skipped (so there is
    // never a "Binary file matches" line) and no submodules or textconv filters
    // Sort order: the subcommand, then -z, then the options in the order the comment above names them
    private static readonly string[] Grep =
    [
        "grep",
        "-z",
        "--no-color",
        "--no-column",
        "--full-name",
        "-I",
        "--no-recurse-submodules",
        "--no-textconv",
    ];

    private static readonly SchemaProperty Pattern = new(
        Name: "pattern",
        Description: "The text to search for: an extended regular expression, or plain text with fixed. A pattern starting with - is still searched for as a pattern",
        Required: true
    );

    private static readonly SchemaProperty Fixed = new(
        Name: "fixed",
        Description: "Search for the pattern as plain text rather than as an extended regular expression",
        Required: false
    )
    {
        Boolean = true,
        DefaultBoolean = false,
    };

    private static readonly SchemaProperty IgnoreCase = new(
        Name: "ignoreCase",
        Description: "Match regardless of case",
        Required: false
    )
    {
        Boolean = true,
        DefaultBoolean = false,
    };

    private static readonly SchemaProperty Output = new(
        Name: "output",
        Description: "files lists each matching file once; lines lists each matching line with its file and line number",
        Required: false
    )
    {
        // Sort order: the default first
        Values = [FILES, LINES],
        DefaultValue = FILES,
    };

    private static readonly SchemaProperty Paths = new(
        Name: "paths",
        Description: "Only search these files or folders, relative to the repository root; each may use the globs * ? and [ ], where * also matches across folders. Defaults to the whole repository",
        Required: false
    )
    {
        StringList = true,
        Minimum = 1,
        Maximum = MAXIMUM_PATHS,
    };

    private static readonly SchemaProperty Ref = new(
        Name: "ref",
        Description: "Search the files at this ref instead of the tracked files in the work tree. "
            + ToolDescriptions.REF,
        Required: false
    );

    private readonly ToolContext _context;

    public GrepTool(ToolContext context)
        : base(
            name: ToolNames.GREP,
            title: "Git grep",
            description: "Searches the tracked files in the work tree, or the files at a ref, for a pattern; untracked, ignored and binary files are not searched. Returns the matching files or, with output lines, each matching line with its path, line number and text. Lists at most 200 matches"
                + ToolDescriptions.FULL_LIST,
            // Sort order: the required pattern, then how it matches, then what is returned, then where to search
            schema: [Pattern, Fixed, IgnoreCase, Output, Paths, Ref],
            hints: ToolHints.LocalReadOnly
        )
    {
        this._context = context;
    }

    protected override async ValueTask<string> ExecuteAsync(
        ToolArguments arguments,
        CancellationToken cancellationToken
    )
    {
        string pattern = ValidatePattern(arguments.GetText(Pattern));
        bool lines = StringComparer.Ordinal.Equals(x: arguments.GetChoice(Output), y: LINES);
        string? revision = arguments.GetText(Ref);
        IReadOnlyList<string> paths = this.ResolvePaths(
            paths: arguments.GetTextList(Paths),
            atRef: revision is not null
        );
        string? commit = revision is null
            ? null
            : await Revisions.ResolveCommitAsync(
                context: this._context,
                revision: revision,
                cancellationToken: cancellationToken
            );

        IReadOnlyList<string> command = BuildCommand(
            arguments: arguments,
            pattern: pattern,
            lines: lines,
            commit: commit,
            paths: paths
        );

        // Exit 1 means nothing matched, which is an answer rather than a failure
        string output = await this._context.RunOrNoneAsync(
            operation: ToolNames.GREP,
            arguments: command,
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        ) ?? string.Empty;

        // At a ref git names each file <sha>:<path>
        string prefix = commit is null ? string.Empty : commit + ":";
        IReadOnlyList<GrepMatch> matches = lines
            ? ParseLines(output: output, prefix: prefix)
            : ParseFiles(output: output, prefix: prefix);

        GrepResponse response = new(
            Sha: commit,
            Pattern: pattern,
            Mode: lines ? LINES : FILES,
            MatchCount: matches.Count,
            Matches: CappedList.Inline(matches),
            Truncated: CappedList.IsTruncated(matches),
            FullListFile: await CappedList.WriteFullListAsync(
                context: this._context,
                entries: matches,
                fileName: FULL_LIST_FILE,
                line: lines ? FormatLine : static match => match.Path,
                cancellationToken: cancellationToken
            )
        );

        return JsonSerializer.Serialize(value: response, jsonTypeInfo: GitMcpJsonContext.Default.GrepResponse);
    }

    private static IReadOnlyList<string> BuildCommand(
        ToolArguments arguments,
        string pattern,
        bool lines,
        string? commit,
        IReadOnlyList<string> paths
    )
    {
        List<string> command = [.. Grep, arguments.GetBoolean(Fixed) ? "-F" : "-E", lines ? "-n" : "-l"];

        if (arguments.GetBoolean(IgnoreCase))
        {
            command.Add("-i");
        }

        // -e keeps a pattern starting with - from being read as an option
        command.AddRange(["-e", pattern]);

        if (commit is not null)
        {
            command.Add(commit);
        }

        command.AddRange(["--", .. paths]);

        return command;
    }

    private static string ValidatePattern(string? pattern)
    {
        if (string.IsNullOrEmpty(pattern))
        {
            throw new ToolArgumentException(EMPTY_PATTERN);
        }

        return pattern.Any(static character => character is < ' ' or '\u007f')
            ? throw new ToolArgumentException(INVALID_PATTERN)
            : pattern;
    }

    private IReadOnlyList<string> ResolvePaths(IReadOnlyList<string>? paths, bool atRef)
    {
        return paths is null
            ? []
            :
            [
                .. paths.Select(path =>
                    atRef
                        ? RepositoryPath.ResolvePatternAtRef(repositoryRoot: this._context.RepositoryRoot, path: path)
                        : RepositoryPath.ResolvePattern(repositoryRoot: this._context.RepositoryRoot, path: path)
                ),
            ];
    }

    // -z -l: each name ends in a NUL and is never quoted
    private static IReadOnlyList<GrepMatch> ParseFiles(string output, string prefix)
    {
        return
        [
            .. output
                .Split(separator: '\0', options: StringSplitOptions.RemoveEmptyEntries)
                .Select(name => new GrepMatch(Path: StripPrefix(name: name, prefix: prefix), Line: null, Text: null)),
        ];
    }

    // -z -n: each match is <name> NUL <line number> NUL <text> newline, so split on NUL every other part is a line
    // number, and the part after it is the text, then a newline, then the next name. The text is cut at its first
    // newline because, being a single line, it holds none, while an unquoted name may
    private static IReadOnlyList<GrepMatch> ParseLines(string output, string prefix)
    {
        List<GrepMatch> matches = [];
        string[] parts = output.Split('\0');
        string name = parts[0];

        for (int index = 1; index + 1 < parts.Length; index += 2)
        {
            string[] textAndNextName = parts[index + 1].Split(separator: '\n', count: 2);

            matches.Add(
                new(
                    Path: StripPrefix(name: name, prefix: prefix),
                    Line: int.Parse(s: parts[index], provider: CultureInfo.InvariantCulture),
                    Text: textAndNextName[0]
                )
            );

            name = textAndNextName[^1];
        }

        return matches;
    }

    private static string StripPrefix(string name, string prefix)
    {
        return name.StartsWith(value: prefix, comparisonType: StringComparison.Ordinal) ? name[prefix.Length..] : name;
    }

    private static string FormatLine(GrepMatch match)
    {
        return match.Path + ":" + match.Line?.ToString(CultureInfo.InvariantCulture) + ":" + match.Text;
    }
}
