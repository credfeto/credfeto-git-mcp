using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Credfeto.Git.Mcp.Tests.Helpers;

internal static class Arguments
{
    public static Dictionary<string, JsonElement> None()
    {
        return [with(StringComparer.Ordinal)];
    }

    // The arguments of a tools/call, written as the JSON object a client would send
    public static Dictionary<string, JsonElement> Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        Dictionary<string, JsonElement> arguments = [with(StringComparer.Ordinal)];

        foreach (JsonProperty property in document.RootElement.EnumerateObject())
        {
            arguments[property.Name] = property.Value.Clone();
        }

        return arguments;
    }

    // A commit message, escaped exactly as a client would send it
    public static Dictionary<string, JsonElement> WithMessage(string message)
    {
        return Parse("{\"message\":\"" + JsonEncodedText.Encode(message) + "\"}");
    }

    // A paths list, each escaped exactly as a client would send it, followed by any further JSON properties such as
    // ,"cached":true
    public static Dictionary<string, JsonElement> WithPaths(IReadOnlyList<string> paths, string more = "")
    {
        return Parse(
            "{\"paths\":["
                + string.Join(
                    separator: ',',
                    values: paths.Select(static path => "\"" + JsonEncodedText.Encode(path) + "\"")
                )
                + "]"
                + more
                + "}"
        );
    }
}
