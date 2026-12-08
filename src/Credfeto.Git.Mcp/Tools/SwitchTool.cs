using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Git;
using Credfeto.Git.Mcp.Json;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Tools.Exceptions;
using Credfeto.Git.Mcp.Validation;

namespace Credfeto.Git.Mcp.Tools;

// Switches to a local branch, or makes a local branch that tracks origin's branch of the same name when only that
// exists. The tool decides which from the refs themselves, so git's own guessing (--guess) is turned off
public sealed class SwitchTool : GitTool
{
    public const string NOT_FOUND =
        "There is no local branch or origin remote-tracking branch with that name; fetch first, or use create_branch";

    private static readonly SchemaProperty Branch = new(
        Name: "branch",
        Description: "The name of the branch to switch to, such as feat/42-add-tool (not origin/...)",
        Required: true
    );

    private readonly ToolContext _context;

    public SwitchTool(ToolContext context)
        : base(
            name: ToolNames.SWITCH,
            title: "Git switch",
            description: "Switches the work tree to an existing local branch, or, when there is only origin's branch of that name, creates a local branch that tracks it and switches to that. "
                + "git refuses when the switch would overwrite local changes; they are never discarded. "
                + "A refusal has git's exit code and a file with its error output. There is no option parameter",
            schema: [Branch],
            hints: new(ReadOnly: false, OpenWorld: false, Destructive: false, Idempotent: true)
        )
    {
        this._context = context;
    }

    protected override async ValueTask<string> ExecuteAsync(
        ToolArguments arguments,
        CancellationToken cancellationToken
    )
    {
        string branch = GitRefName.Validate(arguments.GetText(Branch));
        bool created = await this.SwitchAsync(branch: branch, cancellationToken: cancellationToken);

        SwitchResponse response = await BranchSwitch.DescribeAsync(
            context: this._context,
            operation: ToolNames.SWITCH,
            created: created,
            cancellationToken: cancellationToken
        );

        return JsonSerializer.Serialize(value: response, jsonTypeInfo: GitMcpJsonContext.Default.SwitchResponse);
    }

    // Whether a local branch had to be created to track origin's
    private async ValueTask<bool> SwitchAsync(string branch, CancellationToken cancellationToken)
    {
        GitRunner git = this._context.CreateGit();

        if (
            await GitRefs.ExistsAsync(
                git: git,
                fullRef: GitRefName.Branch(branch),
                cancellationToken: cancellationToken
            )
        )
        {
            await BranchSwitch.SwitchAsync(
                context: this._context,
                operation: ToolNames.SWITCH,
                arguments: ["--no-guess", branch],
                cancellationToken: cancellationToken
            );

            return false;
        }

        // The full ref as the start point, so a local branch named origin/<branch> cannot stand in for it
        string remote = GitRefName.RemoteBranch(remote: ToolContext.ORIGIN, branch: branch);

        if (!await GitRefs.ExistsAsync(git: git, fullRef: remote, cancellationToken: cancellationToken))
        {
            throw new ToolFailedException(NOT_FOUND);
        }

        await BranchSwitch.SwitchAsync(
            context: this._context,
            operation: ToolNames.SWITCH,
            arguments: ["--no-guess", "--track", "-c", branch, remote],
            cancellationToken: cancellationToken
        );

        return true;
    }
}
