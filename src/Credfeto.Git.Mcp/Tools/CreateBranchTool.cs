using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Json;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Remote;
using Credfeto.Git.Mcp.Tools.Exceptions;
using Credfeto.Git.Mcp.Validation;

namespace Credfeto.Git.Mcp.Tools;

// Creates a new local work branch and switches to it. A name already used here or on origin is refused rather than
// reused, so an existing branch is never moved, and the new branch gets no upstream until it is first pushed
public sealed class CreateBranchTool : GitTool
{
    public const string PROTECTED =
        "main, master, develop and release/* are not created by this tool; choose a work branch name";

    public const string EXISTS_LOCALLY = "A local branch with that name already exists; use switch";

    public const string EXISTS_ON_ORIGIN =
        "origin already has a branch with that name; fetch and use switch to track it";

    private static readonly SchemaProperty BranchName = new(
        Name: "name",
        Description: "The name of the new branch, such as feat/42-add-tool",
        Required: true
    );

    private static readonly SchemaProperty Start = new(
        Name: "start",
        Description: "The commit the branch starts at: a branch, tag or sha. Defaults to origin/main",
        Required: false
    )
    {
        DefaultValue = "origin/main",
    };

    private readonly ToolContext _context;

    public CreateBranchTool(ToolContext context)
        : base(
            name: ToolNames.CREATE_BRANCH,
            title: "Git create branch",
            description: "Creates a local branch at start (origin/main by default) and switches to it. "
                + "Refuses main, master, develop and release/*, and a name that already exists locally or on origin. "
                + "git refuses when the switch would overwrite local changes; they are never discarded. "
                + "A refusal has git's exit code and a file with its error output. There is no option parameter",
            schema: [BranchName, Start],
            hints: new(ReadOnly: false, OpenWorld: true, Destructive: false, Idempotent: false)
        )
    {
        this._context = context;
    }

    protected override async ValueTask<string> ExecuteAsync(
        ToolArguments arguments,
        CancellationToken cancellationToken
    )
    {
        string name = GitRefName.Validate(arguments.GetText(BranchName));

        if (CommitPreconditions.IsProtectedBranch(name))
        {
            throw new ToolFailedException(PROTECTED);
        }

        string start = await Revisions.ResolveCommitAsync(
            context: this._context,
            revision: arguments.GetText(Start),
            cancellationToken: cancellationToken
        );

        await this.RequireNewAsync(name: name, cancellationToken: cancellationToken);

        // The sha rather than the caller's start, and no tracking, so the branch never takes start as its upstream
        await BranchSwitch.SwitchAsync(
            context: this._context,
            operation: ToolNames.CREATE_BRANCH,
            arguments: ["--no-track", "-c", name, start],
            cancellationToken: cancellationToken
        );

        SwitchResponse response = await BranchSwitch.DescribeAsync(
            context: this._context,
            operation: ToolNames.CREATE_BRANCH,
            created: true,
            cancellationToken: cancellationToken
        );

        return JsonSerializer.Serialize(value: response, jsonTypeInfo: GitMcpJsonContext.Default.SwitchResponse);
    }

    private async ValueTask RequireNewAsync(string name, CancellationToken cancellationToken)
    {
        if (
            await GitRefs.ExistsAsync(
                git: this._context.CreateGit(),
                fullRef: GitRefName.Branch(name),
                cancellationToken: cancellationToken
            )
        )
        {
            throw new ToolFailedException(EXISTS_LOCALLY);
        }

        await this._context.RequireOriginAsync(cancellationToken);

        // Asked of origin itself, since a branch pushed since the last fetch has no remote-tracking ref here yet
        string remoteRefs = await this._context.RunCheckedAsync(
            operation: ToolNames.CREATE_BRANCH,
            arguments: ["ls-remote", "--heads", ToolContext.ORIGIN, GitRefName.Branch(name)],
            timeout: ToolContext.NetworkTimeout,
            cancellationToken: cancellationToken
        );

        // ls-remote matches a pattern against the end of each ref, so only an exact name counts
        if (LsRemoteParser.Parse(remoteRefs).Any(entry => StringComparer.Ordinal.Equals(x: entry.Name, y: name)))
        {
            throw new ToolFailedException(EXISTS_ON_ORIGIN);
        }
    }
}
