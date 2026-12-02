using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Status;
using Credfeto.Git.Mcp.Tests.Helpers;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Git.Mcp.Tests.Status;

public sealed class OperationReaderTests : TestBase
{
    private const string SHA1 = "0123456789abcdef0123456789abcdef01234567";
    private const string SHA256 = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    [Fact]
    public async Task NothingInProgressIsNullAsync()
    {
        using TemporaryDirectory gitDirectory = new();

        StatusOperation? operation = await OperationReader.ReadAsync(
            gitDirectory: gitDirectory.Path,
            cancellationToken: this.CancellationToken()
        );

        Assert.Null(operation);
    }

    [Fact]
    public async Task AnInteractiveRebaseIsReadAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TemporaryDirectory gitDirectory = new();
        await WriteAsync(
            directory: gitDirectory,
            relative: "rebase-merge",
            files: [("msgnum", "2\n"), ("end", "5\n"), ("onto", SHA256 + "\n"), ("head-name", "refs/heads/feat/x\n")],
            cancellationToken: cancellationToken
        );

        StatusOperation? operation = await OperationReader.ReadAsync(
            gitDirectory: gitDirectory.Path,
            cancellationToken: cancellationToken
        );

        Assert.Equal(
            expected: new StatusOperation(
                Kind: OperationReader.REBASE,
                Step: 2,
                Total: 5,
                Onto: SHA256,
                Branch: "feat/x",
                MergeHead: null
            ),
            actual: operation
        );
    }

    [Fact]
    public async Task AnApplyRebaseIsReadAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TemporaryDirectory gitDirectory = new();
        await WriteAsync(
            directory: gitDirectory,
            relative: "rebase-apply",
            files:
            [
                ("rebasing", string.Empty),
                ("next", "1\r\n"),
                ("last", "3\r\n"),
                ("onto", SHA1 + "\r\n"),
                ("head-name", "detached HEAD\n"),
            ],
            cancellationToken: cancellationToken
        );

        StatusOperation? operation = await OperationReader.ReadAsync(
            gitDirectory: gitDirectory.Path,
            cancellationToken: cancellationToken
        );

        Assert.Equal(
            expected: new StatusOperation(
                Kind: OperationReader.REBASE,
                Step: 1,
                Total: 3,
                Onto: SHA1,
                Branch: null,
                MergeHead: null
            ),
            actual: operation
        );
    }

    [Fact]
    public async Task AnAmSessionIsNotARebaseAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TemporaryDirectory gitDirectory = new();
        await WriteAsync(
            directory: gitDirectory,
            relative: "rebase-apply",
            files: [("next", "1\n"), ("last", "3\n")],
            cancellationToken: cancellationToken
        );

        StatusOperation? operation = await OperationReader.ReadAsync(
            gitDirectory: gitDirectory.Path,
            cancellationToken: cancellationToken
        );

        Assert.Null(operation);
    }

    [Fact]
    public async Task ValuesOfTheWrongShapeAreLeftOutAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TemporaryDirectory gitDirectory = new();
        await WriteAsync(
            directory: gitDirectory,
            relative: "rebase-merge",
            files:
            [
                ("msgnum", "-1\n"),
                ("end", new string(c: '9', count: 5000)),
                ("onto", "--output=/tmp/x\n"),
                ("head-name", "refs/heads/-x\n"),
            ],
            cancellationToken: cancellationToken
        );

        StatusOperation? operation = await OperationReader.ReadAsync(
            gitDirectory: gitDirectory.Path,
            cancellationToken: cancellationToken
        );

        Assert.Equal(
            expected: new StatusOperation(
                Kind: OperationReader.REBASE,
                Step: null,
                Total: null,
                Onto: null,
                Branch: null,
                MergeHead: null
            ),
            actual: operation
        );
    }

    [Fact]
    public async Task ALinkedFileIsNotFollowedAsync()
    {
        if (OperatingSystem.IsWindows())
        {
            // Creating a symbolic link needs extra rights on Windows
            return;
        }

        CancellationToken cancellationToken = this.CancellationToken();
        using TemporaryDirectory gitDirectory = new();
        await WriteAsync(
            directory: gitDirectory,
            relative: "rebase-merge",
            files: [("msgnum", "1\n"), ("end", "1\n")],
            cancellationToken: cancellationToken
        );
        string target = await gitDirectory.WriteAsync(
            relative: "elsewhere",
            content: SHA1 + "\n",
            cancellationToken: cancellationToken
        );
        _ = File.CreateSymbolicLink(
            path: Path.Combine(path1: gitDirectory.Combine("rebase-merge"), path2: "onto"),
            pathToTarget: target
        );

        StatusOperation? operation = await OperationReader.ReadAsync(
            gitDirectory: gitDirectory.Path,
            cancellationToken: cancellationToken
        );

        Assert.NotNull(operation);
        Assert.Null(operation.Onto);
    }

    [Fact]
    public async Task AFileThatCannotBeOpenedIsLeftOutAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TemporaryDirectory gitDirectory = new();
        string mergeHead = await gitDirectory.WriteAsync(
            relative: "MERGE_HEAD",
            content: SHA1 + "\n",
            cancellationToken: cancellationToken
        );

        // An exclusive lock stands in for git replacing the file while it is read
        await using FileStream locked = new(
            path: mergeHead,
            mode: FileMode.Open,
            access: FileAccess.ReadWrite,
            share: FileShare.None
        );

        StatusOperation? operation = await OperationReader.ReadAsync(
            gitDirectory: gitDirectory.Path,
            cancellationToken: cancellationToken
        );

        Assert.Equal(
            expected: new StatusOperation(
                Kind: OperationReader.MERGE,
                Step: null,
                Total: null,
                Onto: null,
                Branch: null,
                MergeHead: null
            ),
            actual: operation
        );
    }

    [Theory]
    [InlineData(SHA1 + "\n", SHA1)]
    [InlineData(SHA256 + "\n", SHA256)]
    [InlineData("--output=/tmp/x\n", null)]
    [InlineData("0123456789ABCDEF0123456789ABCDEF01234567\n", null)]
    public async Task AMergeIsReadAsync(string content, string? expected)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TemporaryDirectory gitDirectory = new();
        _ = await gitDirectory.WriteAsync(
            relative: "MERGE_HEAD",
            content: content,
            cancellationToken: cancellationToken
        );

        StatusOperation? operation = await OperationReader.ReadAsync(
            gitDirectory: gitDirectory.Path,
            cancellationToken: cancellationToken
        );

        Assert.Equal(
            expected: new StatusOperation(
                Kind: OperationReader.MERGE,
                Step: null,
                Total: null,
                Onto: null,
                Branch: null,
                MergeHead: expected
            ),
            actual: operation
        );
    }

    private static async ValueTask WriteAsync(
        TemporaryDirectory directory,
        string relative,
        (string Name, string Content)[] files,
        CancellationToken cancellationToken
    )
    {
        foreach ((string name, string content) in files)
        {
            _ = await directory.WriteAsync(
                relative: Path.Combine(path1: relative, path2: name),
                content: content,
                cancellationToken: cancellationToken
            );
        }
    }
}
