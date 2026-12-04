using System.Text.Json.Serialization;
using Credfeto.Git.Mcp.Models;

namespace Credfeto.Git.Mcp.Json;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
)]
[JsonSerializable(typeof(ApplyResponse))]
[JsonSerializable(typeof(BranchesResponse))]
[JsonSerializable(typeof(CommitResponse))]
[JsonSerializable(typeof(CompareResponse))]
[JsonSerializable(typeof(DiffResponse))]
[JsonSerializable(typeof(FetchResponse))]
[JsonSerializable(typeof(IdentityResponse))]
[JsonSerializable(typeof(LogResponse))]
[JsonSerializable(typeof(LsFilesResponse))]
[JsonSerializable(typeof(LsRemoteResponse))]
[JsonSerializable(typeof(LsTreeResponse))]
[JsonSerializable(typeof(OriginResponse))]
[JsonSerializable(typeof(PushResponse))]
[JsonSerializable(typeof(RevParseResponse))]
[JsonSerializable(typeof(ShowCommitResponse))]
[JsonSerializable(typeof(ShowFileResponse))]
[JsonSerializable(typeof(StagingResponse))]
[JsonSerializable(typeof(StatusResponse))]
public sealed partial class GitMcpJsonContext : JsonSerializerContext;
