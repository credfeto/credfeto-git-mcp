using System.Globalization;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Json;
using Credfeto.Git.Mcp.Models;

namespace Credfeto.Git.Mcp.Tools;

// Fetches a pull request's head from origin and switches to it with HEAD detached. The head is not stored under any
// branch or remote-tracking ref, so nothing here can be mistaken for, or pushed over, a branch of the same name
public sealed class SwitchToPrTool : GitTool
{
    private static readonly SchemaProperty Number = new(
        Name: "number",
        Description: "The pull request number",
        Required: true
    )
    {
        WholeNumber = true,
        Minimum = 1,
        Maximum = int.MaxValue,
    };

    private readonly ToolContext _context;

    public SwitchToPrTool(ToolContext context)
        : base(
            name: ToolNames.SWITCH_TO_PR,
            title: "Git switch to pull request",
            description: "Fetches pull request number's head (refs/pull/<number>/head) from origin and switches to it with HEAD detached, to look at or build it. "
                + "Commit on a branch, not here: use create_branch first. "
                + "git refuses when the switch would overwrite local changes; they are never discarded. "
                + "A refusal has git's exit code and a file with its error output. There is no remote or refspec parameter",
            schema: [Number],
            hints: new(ReadOnly: false, OpenWorld: true, Destructive: false, Idempotent: true)
        )
    {
        this._context = context;
    }

    protected override async ValueTask<string> ExecuteAsync(
        ToolArguments arguments,
        CancellationToken cancellationToken
    )
    {
        int number = arguments.GetInteger(Number);

        await this._context.RequireOriginAsync(cancellationToken);

        _ = await this._context.RunCheckedAsync(
            operation: ToolNames.SWITCH_TO_PR,
            arguments:
            [
                "fetch",
                "--quiet",
                "--no-recurse-submodules",
                "--",
                ToolContext.ORIGIN,
                "refs/pull/" + number.ToString(CultureInfo.InvariantCulture) + "/head",
            ],
            timeout: ToolContext.NetworkTimeout,
            cancellationToken: cancellationToken
        );

        string sha = await BranchSwitch.ShaAsync(
            context: this._context,
            operation: ToolNames.SWITCH_TO_PR,
            revision: "FETCH_HEAD",
            cancellationToken: cancellationToken
        );

        await BranchSwitch.SwitchAsync(
            context: this._context,
            operation: ToolNames.SWITCH_TO_PR,
            arguments: ["--detach", sha],
            cancellationToken: cancellationToken
        );

        SwitchResponse response = await BranchSwitch.DescribeAsync(
            context: this._context,
            operation: ToolNames.SWITCH_TO_PR,
            created: false,
            cancellationToken: cancellationToken
        );

        return JsonSerializer.Serialize(value: response, jsonTypeInfo: GitMcpJsonContext.Default.SwitchResponse);
    }
}
