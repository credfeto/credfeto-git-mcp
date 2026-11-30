using System;
using System.Collections.Generic;
using System.Text.Json;
using Xunit;

namespace Credfeto.Git.Mcp.Tests.Helpers;

// The hostile values every tool that takes a ref or a path must refuse before git runs
public static class ToolRefusals
{
    public const string INVALID_REVISION = "Not a valid revision";
    public const string INVALID_PATH = "Not a valid repository path";

    public static TheoryData<string> Revisions =>
        ["-x", "--output=/tmp/x", "--all", "main..HEAD", ":README.md", "../x", "/etc/passwd", "HEAD@{1}", "HEAD~0"];

    public static TheoryData<string> Paths =>
        [
            "-x",
            "--output=/tmp/x",
            "..",
            "../x",
            "../../etc/passwd",
            "/etc/passwd",
            ":(top)x",
            ":!x",
            "*.md",
            ".git/config",
        ];

    public static Dictionary<string, JsonElement> With(string name, string value)
    {
        return Strings([(name, value)]);
    }

    // Arguments that are all strings, written as JSON so the tool sees exactly what a client would send
    public static Dictionary<string, JsonElement> Strings(IReadOnlyList<(string Name, string Value)> values)
    {
        Dictionary<string, JsonElement> arguments = Arguments.None();

        foreach ((string name, string value) in values)
        {
            using JsonDocument document = JsonDocument.Parse("\"" + JsonEncodedText.Encode(value) + "\"");
            arguments[name] = document.RootElement.Clone();
        }

        return arguments;
    }

    public static void AssertInvalidRevision(string error)
    {
        Assert.StartsWith(
            expectedStartString: INVALID_REVISION,
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
    }

    public static void AssertInvalidPath(string error)
    {
        Assert.StartsWith(
            expectedStartString: INVALID_PATH,
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
    }
}
