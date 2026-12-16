using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Git;
using Credfeto.Git.Mcp.Tests.Helpers;
using Credfeto.Git.Mcp.Validation;
using Credfeto.Git.Mcp.Validation.Exceptions;
using CsCheck;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Git.Mcp.Tests.Validation;

// Differential tests against git itself: whatever GitRefName accepts, git check-ref-format must accept too.
// Each run uses a random seed, and a failure prints the seed and the shrunk name; set the CsCheck_Seed environment
// variable to that seed to replay the same names
public sealed class GitRefNameFuzzTests : TestBase
{
    private const int ITERATIONS = 2000;

    // Each sample starts a git process, so only a few run at once
    private const int THREADS = 4;

    private const string ALLOW_ONE_LEVEL = "--allow-onelevel";

    // Sort order: ordinal
    private const string PLAIN_CHARACTERS = "019ABZ_abz";

    private static readonly TimeSpan GitTimeout = TimeSpan.FromSeconds(30);

    // NUL is left out: it cannot be passed to a process in an argument, so git could never be asked about it
    // Sort order: ordinal
    private static readonly string[] SpecialTokens =
    [
        "\u0001",
        "\t",
        "\n",
        "\u001f",
        " ",
        "*",
        "-",
        ".",
        "..",
        ".lock",
        "/",
        "//",
        ":",
        "?",
        "@",
        "@{",
        "[",
        "\\",
        "^",
        "_",
        "lock",
        "{",
        "}",
        "~",
        "\u007f",
        "é",
        "漢",
    ];

    private static readonly Gen<string> Token = Gen.Frequency(
        (6, Gen.String[Gen.Char[PLAIN_CHARACTERS], 1, 4]),
        (2, OneOf(SpecialTokens))
    );

    private static readonly Gen<string> Name = Token.Array[1, 8].Select(static tokens => string.Concat(tokens));

    [Fact]
    public async Task AnAcceptedNameIsAcceptedByGitAsync()
    {
        int checkedNames = 0;

        await Name.SampleAsync(
            assert: async name =>
            {
                if (!GitRefName.IsValid(name))
                {
                    return;
                }

                _ = Interlocked.Increment(ref checkedNames);
                await AssertGitAcceptsAsync(
                    arguments: [ALLOW_ONE_LEVEL, name],
                    cancellationToken: this.CancellationToken()
                );
            },
            iter: ITERATIONS,
            threads: THREADS
        );

        AssertEnoughWereChecked(checkedNames);
    }

    [Fact]
    public async Task AQualifiedBranchIsAcceptedByGitAsync()
    {
        int checkedNames = 0;

        await Gen.Select(Name, Name, Gen.Bool, static (remote, branch, isRemote) => (remote, branch, isRemote))
            .SampleAsync(
                assert: async sample =>
                {
                    string? reference = Qualify(
                        remote: sample.remote,
                        branch: sample.branch,
                        isRemote: sample.isRemote
                    );

                    if (reference is null)
                    {
                        return;
                    }

                    _ = Interlocked.Increment(ref checkedNames);
                    await AssertGitAcceptsAsync(arguments: [reference], cancellationToken: this.CancellationToken());
                },
                iter: ITERATIONS,
                threads: THREADS
            );

        AssertEnoughWereChecked(checkedNames);
    }

    // The fully qualified ref, or null when GitRefName refuses one of the parts
    private static string? Qualify(string remote, string branch, bool isRemote)
    {
        try
        {
            return isRemote ? GitRefName.RemoteBranch(remote: remote, branch: branch) : GitRefName.Branch(branch);
        }
        catch (InvalidRefNameException)
        {
            return null;
        }
    }

    // A name starting with '-' never reaches git here, as GitRefName refuses it, and check-ref-format has no '--'
    // separator: it would read one as an unknown option
    private static async ValueTask AssertGitAcceptsAsync(
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    )
    {
        GitResult result = await new GitRunner(git: TestGit.Executable, repositoryRoot: Path.GetTempPath()).RunAsync(
            arguments: ["check-ref-format", .. arguments],
            timeout: GitTimeout,
            cancellationToken: cancellationToken
        );

        Assert.True(
            condition: result.Succeeded,
            userMessage: "git check-ref-format "
                + string.Join(separator: ' ', values: arguments)
                + " refused a ref GitRefName accepts (exit "
                + result.ExitCode.ToString(CultureInfo.InvariantCulture)
                + "): "
                + result.Error
        );
    }

    // Without a floor, a generator that rarely made an acceptable name would leave the property checking nothing
    private static void AssertEnoughWereChecked(int checkedNames)
    {
        Assert.True(
            condition: checkedNames > ITERATIONS / 10,
            userMessage: "Only "
                + checkedNames.ToString(CultureInfo.InvariantCulture)
                + " of "
                + ITERATIONS.ToString(CultureInfo.InvariantCulture)
                + " generated names were acceptable"
        );
    }

    private static Gen<string> OneOf(string[] values)
    {
        return Gen.Int[0, values.Length - 1].Select(index => values[index]);
    }
}
