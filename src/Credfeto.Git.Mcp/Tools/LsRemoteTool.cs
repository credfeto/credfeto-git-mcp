using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Json;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Remote;
using Credfeto.Git.Mcp.Validation;

namespace Credfeto.Git.Mcp.Tools;

public sealed class LsRemoteTool : GitTool
{
    public const string FULL_LIST_FILE = "ls_remote.txt";

    private static readonly SchemaProperty Branch = new(
        Name: "branch",
        Description: "Only this branch (a branch name such as feat/9-read-tools, without refs/heads/). Leave out to list every branch",
        Required: false
    );

    private readonly ToolContext _context;

    public LsRemoteTool(ToolContext context)
        : base(
            name: ToolNames.LS_REMOTE,
            title: "Git ls-remote",
            description: "Asks origin for its branches and the sha each points at, without fetching anything. Lists at most 200 branches"
                + ToolDescriptions.FULL_LIST,
            schema: [Branch],
            hints: new(ReadOnly: true, OpenWorld: true)
        )
    {
        this._context = context;
    }

    protected override async ValueTask<string> ExecuteAsync(
        ToolArguments arguments,
        CancellationToken cancellationToken
    )
    {
        string? branch = arguments.GetText(Branch);
        string[] pattern = branch is null ? [] : [GitRefName.Branch(branch)];

        await this._context.RequireOriginAsync(cancellationToken);

        string output = await this._context.RunCheckedAsync(
            operation: ToolNames.LS_REMOTE,
            arguments: ["ls-remote", "--heads", ToolContext.ORIGIN, .. pattern],
            timeout: ToolContext.NetworkTimeout,
            cancellationToken: cancellationToken
        );

        // ls-remote matches a pattern against the end of each ref, so refs/heads/x/refs/heads/<branch> would match too
        IReadOnlyList<RemoteBranch> branches =
        [
            .. LsRemoteParser
                .Parse(output)
                .Where(entry => branch is null || StringComparer.Ordinal.Equals(x: entry.Name, y: branch)),
        ];
        LsRemoteResponse response = new(
            Remote: ToolContext.ORIGIN,
            BranchCount: branches.Count,
            Branches: CappedList.Inline(branches),
            Truncated: CappedList.IsTruncated(branches),
            FullListFile: await CappedList.WriteFullListAsync(
                context: this._context,
                entries: branches,
                fileName: FULL_LIST_FILE,
                line: static entry => entry.Sha + " " + entry.Name,
                cancellationToken: cancellationToken
            )
        );

        return JsonSerializer.Serialize(value: response, jsonTypeInfo: GitMcpJsonContext.Default.LsRemoteResponse);
    }
}
