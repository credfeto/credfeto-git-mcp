using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Git.Mcp.Tools;

// One tool parameter: a string (from a fixed list when Values is set), a whole number from Minimum to Maximum, a
// boolean, or a list of Minimum to Maximum strings
[DebuggerDisplay("Name={Name}, Required={Required}")]
public sealed record SchemaProperty(string Name, string Description, bool Required)
{
    public IReadOnlyList<string>? Values { get; init; }

    public string? DefaultValue { get; init; }

    public bool WholeNumber { get; init; }

    public int Minimum { get; init; }

    public int Maximum { get; init; }

    // Null when the parameter has no default: leaving it out then means "not given"
    public int? DefaultNumber { get; init; }

    public bool Boolean { get; init; }

    public bool DefaultBoolean { get; init; }

    public bool StringList { get; init; }
}
