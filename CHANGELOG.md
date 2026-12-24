# Changelog
All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

<!--
Please ADD ALL Changes to the UNRELEASED SECTION and not a specific release
-->

## [Unreleased]
### Security
### Added
- Expose the replayed commit (replaying) in rebase conflict results and status
- delete_branch accepts allowRewrittenMerged to delete branches already merged under rewritten SHAs
### Fixed
### Changed
- delete_branch keeps the branch and refuses when fetching any remote fails (#44)
- Differential property-based tests of GitRefName against git check-ref-format
### Deprecated
### Removed
### Deployment Changes

<!--
Releases that have at least been deployed to staging, BUT NOT necessarily released to live.  Changes should be moved from [Unreleased] into here as they are merged into the appropriate release branch
-->

## [0.0.9] - 2026-12-15
### Added
- Property-based tests (CsCheck) for RepositoryPath resolution, including pattern and ref variants
### Fixed
- Commit hook timeout set by GIT_MCP_COMMIT_TIMEOUT_MINUTES (max 3 hours); timeouts reported - #32
- RepositoryPath rejects resolved paths starting with '-' or ':' that normalisation let through
- StatusParser skips malformed or truncated status records instead of throwing (#35)
### Changed
- Test dependency xunit.v3.aot.mtp-v2 updated to 4.0.4 to fix NU1603 restore errors

## [0.0.8] - 2026-12-10
### Added
- Read-only `grep` tool for searching tracked file contents (#26)

## [0.0.7] - 2026-12-09
### Added
- Stash tools: stash_push, stash_list, stash_show and stash_pop
### Changed
- SDK - Updated DotNet SDK to 11.0.101

## [0.0.6] - 2026-12-08
### Added
- rebase_on_main, rebase_continue and rebase_abort tools to rebase onto main and handle conflicts
### Changed
- GIT_EDITOR and GIT_SEQUENCE_EDITOR disabled for all git runs so no command waits on an editor

## [0.0.5] - 2026-12-08
### Added
- New branch tools: switch, create_branch, switch_to_pr, fast_forward and delete_branch (#14)
### Fixed
- git runs with LC_ALL=C.UTF-8, so commit hooks such as ansible-lint get a UTF-8 locale
### Changed
- Dependencies - Updated FunFair.CodeAnalysis to 7.2.32.2718

## [0.0.4] - 2026-12-04
### Added
- show_file, show_commit, rev_parse, compare, branches, ls_files, identity, origin, ls_remote, ls_tree
- status, diff and log: path, ref, context, not_in_main, signatures and include_ignored options
- Staging tools add, restore, rm, mv and apply with validated paths
- Added `commit` and `amend_message` tools that always run hooks and sign with the configured identity
- Added `push` tool to push the current branch to origin, refusing protected or default branches

## [0.0.3] - 2026-11-24
### Added
- git MCP server (credfeto-git-mcp): read-only status, diff, log and fetch tools; tools/list sorted

## [0.0.2] - 2026-11-15
### Changed
- SDK - Updated DotNet SDK to 11.0.100

## [0.0.1] - 2026-11-04
### Changed
- SDK - Updated DotNet SDK to 11.0.100-rc.3.26522.148

## [0.0.0] - Project created