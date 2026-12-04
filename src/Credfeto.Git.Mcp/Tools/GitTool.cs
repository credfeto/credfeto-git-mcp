using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Tools.Exceptions;
using Credfeto.Git.Mcp.Validation.Exceptions;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Credfeto.Git.Mcp.Tools;

// A tool with a hand-built schema and no reflection-based binding. Every argument is checked against the schema
// before the tool runs
public abstract class GitTool : McpServerTool
{
    protected GitTool(
        string name,
        string title,
        string description,
        IReadOnlyList<SchemaProperty> schema,
        ToolHints hints
    )
    {
        this.Schema = schema;
        this.ProtocolTool = new()
        {
            Name = name,
            Title = title,
            Description = description,
            InputSchema = ToolSchema.Create(schema),
            Annotations = new()
            {
                Title = title,
                ReadOnlyHint = hints.ReadOnly,
                DestructiveHint = hints.Destructive,
                IdempotentHint = hints.Idempotent,
                OpenWorldHint = hints.OpenWorld,
            },
        };
    }

    public IReadOnlyList<SchemaProperty> Schema { get; }

    public override Tool ProtocolTool { get; }

    public override IReadOnlyList<object> Metadata => [];

    public override ValueTask<CallToolResult> InvokeAsync(
        RequestContext<CallToolRequestParams> request,
        CancellationToken cancellationToken = default
    )
    {
        IToolProgress? progress = request.Params.ProgressToken is { } token
            ? new McpToolProgress(server: request.Server, token: token)
            : null;

        return this.CallAsync(
            arguments: request.Params.Arguments,
            progress: progress,
            cancellationToken: cancellationToken
        );
    }

    // progress is null when the client gave no progress token
    public async ValueTask<CallToolResult> CallAsync(
        IEnumerable<KeyValuePair<string, JsonElement>>? arguments,
        IToolProgress? progress,
        CancellationToken cancellationToken
    )
    {
        try
        {
            ToolArguments parsed = new(arguments: arguments, schema: this.Schema);
            string json = await this.ExecuteAsync(
                arguments: parsed,
                progress: progress,
                cancellationToken: cancellationToken
            );

            return Result(text: json, isError: false);
        }
        catch (Exception exception)
            when (exception
                    is ToolArgumentException
                        or ToolFailedException
                        or InvalidRefNameException
                        or InvalidRevisionException
                        or InvalidRepositoryPathException
            )
        {
            // These messages are fixed text (at most naming a file the server wrote), never caller input or git output
            return Result(text: exception.Message, isError: true);
        }
    }

    // Only the tools that report progress need the reporter
    protected virtual ValueTask<string> ExecuteAsync(
        ToolArguments arguments,
        IToolProgress? progress,
        CancellationToken cancellationToken
    )
    {
        return this.ExecuteAsync(arguments: arguments, cancellationToken: cancellationToken);
    }

    protected abstract ValueTask<string> ExecuteAsync(ToolArguments arguments, CancellationToken cancellationToken);

    private static CallToolResult Result(string text, bool isError)
    {
        return new() { Content = [new TextContentBlock { Text = text }], IsError = isError };
    }
}
