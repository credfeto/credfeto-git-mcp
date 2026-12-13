using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipelines;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Configuration;
using Credfeto.Git.Mcp.Server;
using Credfeto.Git.Mcp.Tests.Helpers;
using Credfeto.Git.Mcp.Tools;
using FunFair.Test.Common;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Server;
using Xunit;

namespace Credfeto.Git.Mcp.Tests.Protocol;

public sealed class McpServerTests : TestBase
{
    private const string INITIALIZE =
        """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"probe","version":"1.0"}}}""";

    private const string INITIALIZED = """{"jsonrpc":"2.0","method":"notifications/initialized"}""";
    private const string LIST_TOOLS = """{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}""";

    [Fact]
    public async Task ToolsAreListedInNameOrderAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TemporaryDirectory directory = new();
        GitMcpEnvironment environment = new(
            RepositoryRoot: directory.Path,
            RepositoryRootSource: RepositoryRootSource.VARIABLE,
            OutputDirectory: directory.Combine("output"),
            CommitTimeout: GitMcpEnvironment.MaximumCommitTimeout
        );
        McpServerOptions options = Program.CreateOptions(
            environment: environment,
            git: TestGit.Executable,
            output: new(environment.OutputDirectory)
        );

        IReadOnlyList<string> names = await ListToolsAsync(options: options, cancellationToken: cancellationToken);

        Assert.Equal(
            expected:
            [
                "add",
                "amend_message",
                "apply",
                "branches",
                "commit",
                "compare",
                "create_branch",
                "delete_branch",
                "diff",
                "fast_forward",
                "fetch",
                "grep",
                "identity",
                "log",
                "ls_files",
                "ls_remote",
                "ls_tree",
                "mv",
                "origin",
                "push",
                "rebase_abort",
                "rebase_continue",
                "rebase_on_main",
                "restore",
                "rev_parse",
                "rm",
                "show_commit",
                "show_file",
                "stash_list",
                "stash_pop",
                "stash_push",
                "stash_show",
                "status",
                "switch",
                "switch_to_pr",
            ],
            actual: names
        );
        Assert.Equal(expected: [.. names.Order(System.StringComparer.OrdinalIgnoreCase)], actual: names);
    }

    [Fact]
    public async Task ACommitWithAProgressTokenSendsProgressAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CommitRepository.CreateAsync(cancellationToken);
        await CommitRepository.StageAsync(repository: repository, cancellationToken: cancellationToken);

        IReadOnlyList<string> lines = await CallAsync(
            repository: repository,
            request: """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"commit","arguments":{"message":"subject\n"},"_meta":{"progressToken":"commit-1"}}}""",
            cancellationToken: cancellationToken
        );

        using JsonDocument progress = JsonDocument.Parse(
            Assert.Single(lines, static line =>
                line.Contains(value: "notifications/progress", comparisonType: StringComparison.Ordinal)
            )
        );
        JsonElement parameters = progress.RootElement.GetProperty("params");
        Assert.Equal(expected: "commit-1", actual: parameters.GetProperty("progressToken").GetString());
        Assert.Equal(expected: 1, actual: parameters.GetProperty("progress").GetInt32());

        using JsonDocument response = JsonDocument.Parse(lines[^1]);
        Assert.False(
            condition: response.RootElement.GetProperty("result").GetProperty("isError").GetBoolean(),
            userMessage: lines[^1]
        );
    }

    [Fact]
    public async Task ACommitWithoutAProgressTokenIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CommitRepository.CreateAsync(cancellationToken);
        await CommitRepository.StageAsync(repository: repository, cancellationToken: cancellationToken);

        IReadOnlyList<string> lines = await CallAsync(
            repository: repository,
            request: """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"commit","arguments":{"message":"subject\n"}}}""",
            cancellationToken: cancellationToken
        );

        using JsonDocument response = JsonDocument.Parse(lines[^1]);
        JsonElement result = response.RootElement.GetProperty("result");
        Assert.True(condition: result.GetProperty("isError").GetBoolean(), userMessage: lines[^1]);
        Assert.Equal(
            expected: HookedCommitTool.PROGRESS_TOKEN_REQUIRED,
            actual: result.GetProperty("content")[0].GetProperty("text").GetString()
        );
    }

    private static async ValueTask<IReadOnlyList<string>> CallAsync(
        TestRepository repository,
        string request,
        CancellationToken cancellationToken
    )
    {
        GitMcpEnvironment environment = new(
            RepositoryRoot: repository.Root,
            RepositoryRootSource: RepositoryRootSource.VARIABLE,
            OutputDirectory: repository.OutputDirectory,
            CommitTimeout: GitMcpEnvironment.MaximumCommitTimeout
        );
        McpServerOptions options = Program.CreateOptions(
            environment: environment,
            git: await TestGit.HermeticExecutableAsync(cancellationToken),
            output: new(environment.OutputDirectory)
        );

        return await ExchangeAsync(options: options, request: request, cancellationToken: cancellationToken);
    }

    private static async ValueTask<IReadOnlyList<string>> ListToolsAsync(
        McpServerOptions options,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<string> lines = await ExchangeAsync(
            options: options,
            request: LIST_TOOLS,
            cancellationToken: cancellationToken
        );
        using JsonDocument listed = JsonDocument.Parse(lines[^1]);

        return
        [
            .. listed
                .RootElement.GetProperty("result")
                .GetProperty("tools")
                .EnumerateArray()
                .Select(static tool => tool.GetProperty("name").GetString() ?? string.Empty),
        ];
    }

    // Every line the server sends after the initialisation, up to and including the answer to the request, whose id
    // must be 2
    private static async ValueTask<IReadOnlyList<string>> ExchangeAsync(
        McpServerOptions options,
        string request,
        CancellationToken cancellationToken
    )
    {
        Pipe clientToServer = new();
        Pipe serverToClient = new();

        await using StreamServerTransport transport = new(
            clientToServer.Reader.AsStream(),
            serverToClient.Writer.AsStream(),
            "test",
            NullLoggerFactory.Instance
        );

        Task<IReadOnlyList<string>> client = ClientAsync(
            clientToServer: clientToServer,
            serverToClient: serverToClient,
            request: request,
            cancellationToken: cancellationToken
        );
        await GitMcpServer.RunAsync(options: options, transport: transport, cancellationToken: cancellationToken);

        return await client;
    }

    private static async Task<IReadOnlyList<string>> ClientAsync(
        Pipe clientToServer,
        Pipe serverToClient,
        string request,
        CancellationToken cancellationToken
    )
    {
        await using Stream toServer = clientToServer.Writer.AsStream();
        using StreamReader fromServer = new(serverToClient.Reader.AsStream());

        try
        {
            await SendAsync(toServer: toServer, message: INITIALIZE, cancellationToken: cancellationToken);
            _ = await ReceiveAsync(fromServer: fromServer, id: 1, cancellationToken: cancellationToken);
            await SendAsync(toServer: toServer, message: INITIALIZED, cancellationToken: cancellationToken);
            await SendAsync(toServer: toServer, message: request, cancellationToken: cancellationToken);

            return await ReceiveAsync(fromServer: fromServer, id: 2, cancellationToken: cancellationToken);
        }
        finally
        {
            // End of input ends the session, as when a client closes the server's stdin
            await clientToServer.Writer.CompleteAsync();
        }
    }

    private static async ValueTask SendAsync(Stream toServer, string message, CancellationToken cancellationToken)
    {
        await toServer.WriteAsync(buffer: Encoding.UTF8.GetBytes(message + "\n"), cancellationToken: cancellationToken);
        await toServer.FlushAsync(cancellationToken);
    }

    // The lines read up to and including the answer with the given id
    private static async ValueTask<IReadOnlyList<string>> ReceiveAsync(
        StreamReader fromServer,
        int id,
        CancellationToken cancellationToken
    )
    {
        List<string> lines = [];

        while (true)
        {
            string line = await fromServer.ReadLineAsync(cancellationToken)
                ?? throw new EndOfStreamException("The server closed its output");
            lines.Add(line);

            using JsonDocument document = JsonDocument.Parse(line);

            if (
                document.RootElement.TryGetProperty(propertyName: "id", value: out JsonElement responseId)
                && responseId.ValueKind == JsonValueKind.Number
                && responseId.GetInt32() == id
            )
            {
                return lines;
            }
        }
    }
}
