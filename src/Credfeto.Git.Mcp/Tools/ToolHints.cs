using System.Diagnostics;

namespace Credfeto.Git.Mcp.Tools;

// The MCP annotations a tool advertises about what it touches
[DebuggerDisplay("ReadOnly={ReadOnly}, OpenWorld={OpenWorld}, Destructive={Destructive}, Idempotent={Idempotent}")]
public readonly record struct ToolHints(bool ReadOnly, bool OpenWorld, bool Destructive = false, bool Idempotent = true)
{
    public static ToolHints LocalReadOnly { get; } = new(ReadOnly: true, OpenWorld: false);
}
