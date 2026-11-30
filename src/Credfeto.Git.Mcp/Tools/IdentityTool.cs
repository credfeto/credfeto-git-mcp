using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Git;
using Credfeto.Git.Mcp.Json;
using Credfeto.Git.Mcp.Models;

namespace Credfeto.Git.Mcp.Tools;

public sealed class IdentityTool : GitTool
{
    private const string NAME = "user.name";
    private const string EMAIL = "user.email";
    private const string SIGNING_KEY = "user.signingkey";
    private const string GPG_SIGN = "commit.gpgsign";
    private const string HOOKS_PATH = "core.hooksPath";

    // git normalises any boolean spelling (yes, on, 1) to true or false
    private static readonly string[] Bool = ["--bool"];

    private readonly ToolContext _context;

    public IdentityTool(ToolContext context)
        : base(
            name: ToolNames.IDENTITY,
            title: "Git identity",
            description: "The commit identity and signing settings git would use in the repository: user.name, user.email, whether user.signingkey is set (the key is not returned), commit.gpgsign and core.hooksPath. Each is null when it is not set. Only these keys are read and config is never written",
            schema: [],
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
        string? signingKey = await this.GetAsync(key: SIGNING_KEY, cancellationToken: cancellationToken);
        string? gpgSign = await this.GetAsync(key: GPG_SIGN, options: Bool, cancellationToken: cancellationToken);

        IdentityResponse response = new(
            Name: await this.GetAsync(key: NAME, cancellationToken: cancellationToken),
            Email: await this.GetAsync(key: EMAIL, cancellationToken: cancellationToken),
            SigningKeySet: !string.IsNullOrEmpty(signingKey),
            GpgSign: gpgSign is null ? null : StringComparer.Ordinal.Equals(x: gpgSign, y: "true"),
            HooksPath: await this.GetAsync(key: HOOKS_PATH, cancellationToken: cancellationToken)
        );

        return JsonSerializer.Serialize(value: response, jsonTypeInfo: GitMcpJsonContext.Default.IdentityResponse);
    }

    // config --get exits 1 when the key is not set: an answer, not a failure
    private ValueTask<string?> GetAsync(string key, CancellationToken cancellationToken)
    {
        return this.GetAsync(key: key, options: [], cancellationToken: cancellationToken);
    }

    private async ValueTask<string?> GetAsync(
        string key,
        IReadOnlyList<string> options,
        CancellationToken cancellationToken
    )
    {
        GitResult result = await this._context.RunAsync(
            arguments: ["config", .. options, "--get", key],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        return result.ExitCode switch
        {
            0 => result.Output.TrimEnd('\n'),
            1 => null,
            _ => throw await this._context.FailureAsync(
                operation: "config",
                result: result,
                cancellationToken: cancellationToken
            ),
        };
    }
}
