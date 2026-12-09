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
[JsonSerializable(typeof(DeleteBranchResponse))]
[JsonSerializable(typeof(DiffResponse))]
[JsonSerializable(typeof(FastForwardResponse))]
[JsonSerializable(typeof(FetchResponse))]
[JsonSerializable(typeof(GrepResponse))]
[JsonSerializable(typeof(IdentityResponse))]
[JsonSerializable(typeof(LogResponse))]
[JsonSerializable(typeof(LsFilesResponse))]
[JsonSerializable(typeof(LsRemoteResponse))]
[JsonSerializable(typeof(LsTreeResponse))]
[JsonSerializable(typeof(OriginResponse))]
[JsonSerializable(typeof(PushResponse))]
[JsonSerializable(typeof(RebaseResponse))]
[JsonSerializable(typeof(RevParseResponse))]
[JsonSerializable(typeof(ShowCommitResponse))]
[JsonSerializable(typeof(ShowFileResponse))]
[JsonSerializable(typeof(StagingResponse))]
[JsonSerializable(typeof(StashListResponse))]
[JsonSerializable(typeof(StashPopResponse))]
[JsonSerializable(typeof(StashPushResponse))]
[JsonSerializable(typeof(StashShowResponse))]
[JsonSerializable(typeof(StatusResponse))]
[JsonSerializable(typeof(SwitchResponse))]
public sealed partial class GitMcpJsonContext : JsonSerializerContext;
