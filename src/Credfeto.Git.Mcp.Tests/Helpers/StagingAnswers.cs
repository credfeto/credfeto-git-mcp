using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Credfeto.Git.Mcp.Tests.Helpers;

internal static class StagingAnswers
{
    private const string CLEAN = "clean";

    // Each change of a staging answer as "<path>: <before> -> <after>", with clean for a missing state
    public static IReadOnlyList<string> Changes(JsonElement answer)
    {
        return
        [
            .. answer
                .GetProperty("changes")
                .EnumerateArray()
                .Select(static change =>
                    change.GetProperty("path").GetString()
                    + ": "
                    + State(change: change, name: "before")
                    + " -> "
                    + State(change: change, name: "after")
                ),
        ];
    }

    private static string State(JsonElement change, string name)
    {
        return change.TryGetProperty(propertyName: name, value: out JsonElement state)
            ? state.GetString() ?? CLEAN
            : CLEAN;
    }
}
