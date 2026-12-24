# credfeto-git-mcp

An MCP server that gives agents a fixed set of git operations with validated inputs, so an agent never composes a git
command line itself. It speaks MCP over stdio and ships as a trimmed Native AOT dotnet tool.

Clients register it under the server name `git`, so its tools appear as `mcp__git__<tool>`.

## Build Status

| Branch  | Status                                                |
|---------|-------------------------------------------------------|
| main    | [![Build: Pre-Release][pre-release-img]][pre-release] |
| release | [![Build: Release][release-img]][release]             |

## Projects

| Project | What it is |
| --- | --- |
| `Credfeto.Git.Mcp` | The server (`credfeto-git-mcp`): a Native AOT executable for `linux-x64`, with a framework-dependent `any` package for every other platform. |
| `Credfeto.Git.Mcp.Tests` | Unit tests, using temporary git repositories isolated from the user's hooks, signing and identity. |

### Property-based tests

The property-based tests (CsCheck) use a new random seed on every run, so each run tries different inputs. When one fails, its message gives the seed, for example `Set seed: "f3KyZVo_W2y2" or -e CsCheck_Seed=f3KyZVo_W2y2 to reproduce`. Set the `CsCheck_Seed` environment variable to that value to run the same inputs again; leave it unset for random seeds.

## Tools

`tools/list` returns the tools sorted by name.

| Tool | Parameters | What it does |
| --- | --- | --- |
| `add` | `paths`: 1 to 200 files or folders; `all`: boolean, default false (exactly one of `paths` or `all`) | Stages the given paths, or with `all` every new, changed and deleted file in the work tree. Ignored files are never added: naming one refuses the whole call and stages nothing. Returns each path whose state changed, with its state before and after (at most 200 listed; the full list goes to a file when there are more). |
| `amend_message` | `message`: the whole commit message (required) | Replaces the message of `HEAD`, kept exactly as given, without changing its files or parent, and signs the new commit with the configured key. The repository's hooks always run. The call must carry a progress token (`_meta.progressToken`), and progress is sent while the hooks run, for up to the commit timeout (`GIT_MCP_COMMIT_TIMEOUT_MINUTES`, 3 hours unless set lower). Refused when `HEAD` is on any remote-tracking ref (it has been pushed), when anything is staged, when there is no commit, on `main`, `master`, `develop` or `release/*` or a detached `HEAD`, during a rebase or merge or with unmerged entries, or when `user.name`, `user.email` or `user.signingkey` is not configured. Returns the new sha and the commit's files (at most 200 listed; the full list goes to a file when there are more). When git or a hook refuses, `HEAD` is left as it was, and `committed` is false with git's exit code and the path of a file holding the hook and git output. When the hooks run past the commit timeout, git is stopped, `HEAD` is left as it was, and `committed` is false with `timedOut` true, `elapsedSeconds` and the path of a file holding the output so far. Either way, `hookChangedFiles` lists the tracked files that gained unstaged changes during the run. |
| `apply` | `patch`: patch text (required); `check`: boolean, default false; `index`: boolean, default false | Applies a text patch, as `git diff` writes it, to the work tree, and with `index` to the index as well so its changes are staged. All or nothing: a patch that does not apply cleanly changes nothing. With `check` it only reports whether the patch applies, and git's reason in a file when it does not. Returns the files the patch touches and each path whose state changed (at most 200 listed; the full list goes to a file when there are more). |
| `branches` | `remote`: boolean, default false; `issue`: issue number | The local branches, or with `remote` the `origin` remote-tracking branches, sorted by name: each with its sha, upstream, ahead and behind counts, whether the upstream is gone and whether it is the current branch. `issue` keeps only branches named `<type>/<issue>-...`. At most 200 listed; the full list goes to a file when there are more. |
| `commit` | `message`: the whole commit message (required) | Commits what is staged, with the message kept exactly as given, signed with the configured key. The repository's hooks always run. The call must carry a progress token (`_meta.progressToken`), and progress is sent while the hooks run, for up to the commit timeout (`GIT_MCP_COMMIT_TIMEOUT_MINUTES`, 3 hours unless set lower). Refused when the message is empty, when nothing is staged, on `main`, `master`, `develop` or `release/*` or a detached `HEAD`, during a rebase or merge or with unmerged entries, or when `user.name`, `user.email` or `user.signingkey` is not configured. Returns the new commit's sha and files (at most 200 listed; the full list goes to a file when there are more). When git or a hook refuses the commit, nothing is committed, the index is left as it was, and `committed` is false with git's exit code and the path of a file holding the hook and git output. When the hooks run past the commit timeout, git is stopped, nothing is committed, and `committed` is false with `timedOut` true, `elapsedSeconds` and the path of a file holding the output so far. Either way, `hookChangedFiles` lists the tracked files that gained unstaged changes during the run. |
| `compare` | `base`: ref, default `origin/main`; `head`: ref, default `HEAD` | How many commits `head` is ahead of and behind `base`, the sha of their merge base (null when they share no history), and whether `head` is already merged into `base`. |
| `create_branch` | `name`: branch name (required); `start`: ref, default `origin/main` | Creates a branch at `start` and switches to it, without an upstream (`push` sets one). Refused for `main`, `master`, `develop` and `release/*`, and when a local branch or a branch on `origin` (asked with `ls-remote`, so one not fetched yet still counts) already has the name. git refuses when the switch would overwrite local changes. Returns the branch, its sha and that it was created. |
| `delete_branch` | `name`: local branch name (required); `allowRewrittenMerged`: boolean, default false | Fetches every remote with pruning, then deletes the local branch with `git branch -d`. If fetching any remote fails the branch is kept, and the refusal has the fetch's exit code and a file with its error output. Refused for `main`, `master`, `develop` and `release/*`, a branch that does not exist locally, a branch checked out in any work tree, and a branch with commits that are on no remote-tracking branch; git itself refuses a branch it does not consider merged. With `allowRewrittenMerged`, a branch with commits on no remote-tracking branch is deleted with `git branch -D` only when its changes are already on `origin/main` under rewritten shas (rebase or squash merged): `git cherry` marks every commit as already applied (and the branch has no merge commits of its own), or `git merge-tree` shows merging it into `origin/main` would change nothing. When neither check passes the branch is kept, and the refusal names a file listing the commits and paths that are not on `origin/main`. Never deletes a remote branch. Returns the branch, the sha it pointed at and, when `-D` was used, `mergeCheck`: `cherry` or `merge-tree`, the check that passed. |
| `diff` | `base`: `main`, `staged`, `unstaged`, `head` or `ref` (required); `ref`: ref (required when `base` is `ref`, not allowed otherwise); `paths`: 1 to 50 paths; `context`: 0 to 10 lines, default git's 3 | Summarises a diff: each file with its insertions and deletions (at most 200 listed), and the totals. The full patch is written to a file and its path is returned. `main` compares the merge base of `HEAD` and `origin/main` (or the local `main` when there is no `origin/main`) with `HEAD`, so it shows the branch's commits; `ref` does the same against the merge base of `HEAD` and `ref`; `staged` compares `HEAD` with the index; `unstaged` compares the index with the work tree; `head` compares `HEAD` with the work tree (untracked files are not included). `paths` limits the diff to those files and folders. |
| `fast_forward` | none | Fetches `origin` and fast-forwards the current branch to its upstream. Refused on a detached `HEAD`, a branch with no upstream, an upstream that is not on `origin` or that `origin` no longer has, and a branch that has commits its upstream does not (it is never merged, rebased or reset). git refuses when the update would overwrite local changes. Returns the branch, its upstream, the sha before and after, and whether it moved; a branch already containing its upstream is left as it is. |
| `fetch` | none | Fetches `origin`, pruning its remote-tracking refs that are gone from it, and lists the `origin` remote-tracking refs that were added, updated or removed (at most 100 of each). Local branches and the work tree are not changed. |
| `grep` | `pattern`: text to search for (required); `fixed`: boolean, default false; `ignoreCase`: boolean, default false; `output`: `files` or `lines`, default `files`; `paths`: 1 to 200 files, folders or globs; `ref`: ref | Searches the tracked files in the work tree, or the files at `ref`, for `pattern`: an extended regular expression, or plain text with `fixed`. A pattern starting with `-` is still a pattern, and one with a newline or other control character is refused. Untracked, ignored and binary files are not searched, and git config never changes how the pattern matches or how the output is read. `paths` limits the search, and may use the globs `*`, `?` and `[ ]` (`*` also matches across folders). `files` lists each matching file once; `lines` lists each matching line with its path, line number and text. No match gives an empty list. At most 200 listed; the full list goes to a file when there are more. |
| `identity` | none | The commit identity and signing settings git would use: `user.name`, `user.email`, whether `user.signingkey` is set (the key itself is not returned), `commit.gpgsign` and `core.hooksPath`, each null when not set. Config is never written. |
| `log` | `count`: 1 to 100, default 20; `ref`: ref, default `HEAD`; `not_in_main`: boolean; `path`: path; `signatures`: boolean | The most recent commits reachable from `ref`, newest first: sha, author name, author date and subject, and with `signatures` each commit's signature status (git's `%G?` letter). `not_in_main` leaves out the commits already on `origin/main` (or the local `main` when there is no `origin/main`); `path` keeps only the commits that touch it. A branch with no commits yet gives an empty list. |
| `ls_files` | `path`: folder, default the root; `ref`: ref; `untracked`: boolean; `ignored`: boolean | The tracked files under a folder, from the index or at `ref`, with each name exactly as stored, and optionally the untracked and ignored files (not with `ref`); an ignored folder is listed once, ending in `/`. At most 200 listed; the full list goes to a file when there are more. |
| `ls_remote` | `branch`: branch name | Asks `origin` for its branches (or just `branch`) and the sha each points at, without fetching anything. At most 200 listed; the full list goes to a file when there are more. |
| `ls_tree` | `ref`: ref (required); `path`: folder, default the root | The entries directly in a folder at a ref (not recursive), each with its path, mode and type (`blob`, `tree` or `commit` for a submodule). At most 200 listed; the full list goes to a file when there are more. |
| `mv` | `from`: tracked file or folder (required); `to`: path (required) | Moves or renames a tracked file or folder and stages the move. `to` must not exist yet, not even as a dangling symlink, and its folder must. Returns each path whose state changed, with its state before and after. |
| `origin` | none | The host, owner and repository name of the `origin` remote, read from its URL (ssh, https, scp-style or a local path, where host and owner are null). User info and the URL itself are never returned. |
| `push` | `force_with_lease`: boolean, default false | Pushes the current branch to the branch of the same name on `origin`, setting it as the upstream when the branch has none. The repository's pre-push hook always runs, for up to 30 minutes. With `force_with_lease` a branch that is not a fast-forward of `origin`'s replaces it, but only when `origin`'s branch is still where it was last fetched. Refused on `main`, `master`, `develop`, `release/*` or `origin`'s default branch, on a detached `HEAD`, during a rebase or merge, and with `force_with_lease` when `origin` has no such branch as last fetched. Returns the branch's sha on `origin` before and after the push, whether the upstream was set, and the messages `origin` sent (at most 200 listed). git's whole output is written to a file; when the push is rejected, nothing is retried, and `pushed` is false with git's exit code. |
| `rebase_abort` | none | Aborts the rebase in progress, putting the branch and work tree back as they were before it started. Refused when no rebase is in progress (a merge is left alone). Returns the branch and the restored `HEAD`. |
| `rebase_continue` | none | Continues the rebase in progress once every conflict is resolved and staged, keeping each commit's message. The repository's hooks always run, for up to 30 minutes. Refused when no rebase is in progress or the index still has unmerged entries. Returns the same answer as `rebase_on_main`: `rebased`, or `conflict` (with `replaying`) when a later commit conflicts. |
| `rebase_on_main` | none | Fetches `origin` and rebases the current branch onto `origin/main`, never interactively. The repository's hooks always run, for up to 30 minutes. Refused on `main`, `master`, `develop` or `release/*`, on a detached `HEAD`, during a rebase or merge, when `origin` has no `main`, and when `origin` has the branch but it is not where the local branch is (push or fast-forward first). Returns `up_to_date` when the branch already contains `origin/main`; `rebased` with the new `HEAD` and whether pushing it needs `force_with_lease` (`origin` has the branch); or `conflict` with the conflicted files (at most 200 listed; the full list goes to a file when there are more), the step and total, `replaying` (the sha of the original commit being applied, also readable as the `REBASE_HEAD` ref), git's exit code and the path of a file holding git and hook output, leaving the rebase in progress for `rebase_continue` or `rebase_abort`. A hook that refuses before the rebase starts is reported as a failure, with nothing in progress. |
| `restore` | `paths`: 1 to 200 files or folders (required); `staged`: boolean, default false; `worktree`: boolean, default false (at least one of them); `source`: ref | With `staged`, unstages the changes to the paths; with `worktree`, discards their unstaged changes, which cannot be got back. `source` restores them as they are at that ref instead of from `HEAD` (for `staged`) or the index (for `worktree`). Returns each path whose state changed (at most 200 listed; the full list goes to a file when there are more). |
| `rev_parse` | `ref`: ref (required) | The full and short sha of the commit a ref points at. |
| `rm` | `paths`: 1 to 200 tracked files or folders (required); `cached`: boolean, default false; `recursive`: boolean, default false | Removes tracked files from the index and the work tree, or with `cached` from the index only, keeping the files. A folder needs `recursive`. A file with changes that are not committed is refused. Returns each path whose state changed (at most 200 listed; the full list goes to a file when there are more). |
| `show_commit` | `ref`: ref (required) | A commit's sha, author, date, signature status, subject and body, and each changed file with its insertions and deletions (at most 200 listed) plus the totals; a merge is compared with its first parent. The full patch is written to a file and its path is returned. |
| `show_file` | `ref`: ref (required); `path`: file (required) | The content of a file as it is at a ref, such as `COVERAGE.md` at `origin/main`. Text up to 64 KiB is returned inline, larger text goes to a file; a binary file is reported with its size only. No textconv or other filters are applied. |
| `stash_list` | none | The stash entries, newest first: each entry's index (0 is the newest), sha, the branch it was made on (left out for a detached `HEAD`) and its message. At most 200 listed; the full list goes to a file when there are more. An empty stash gives an empty list. |
| `stash_pop` | `index`: 0 to 10000, default 0 | Applies the stash entry at `index` to the work tree and removes it from the stash, returning `popped` with the entry. When applying it leaves conflicts, the entry is kept in the stash and the answer is `conflict` with the files left unmerged (at most 200 listed; the full list goes to a file when there are more), git's exit code and the path of a file holding git's output. Refused when there is no entry at `index` or there are already unmerged files; git refuses, changing nothing, when the pop would overwrite local changes. |
| `stash_push` | `message`: one line of text; `include_untracked`: boolean, default true | Saves the staged and unstaged changes, and the untracked files unless `include_untracked` is false, to a new stash entry and puts the work tree back to `HEAD`. Ignored files are never stashed. Refused when there is nothing to stash. Returns the new entry: index 0, its sha, the branch it was made on and its message. |
| `stash_show` | `index`: 0 to 10000, default 0 | A stash entry's sha, branch and message, and each file it changes, untracked files included, with its insertions and deletions (at most 200 listed) plus the totals. The full patch is written to a file and its path is returned. Refused when there is no entry at `index`. |
| `status` | `include_ignored`: boolean, default false | The current branch (null when `HEAD` is detached), its upstream with ahead and behind counts, the changed, renamed, copied, unmerged and untracked entries (at most 200 listed; the full list goes to a file when there are more), and any rebase (step, total, onto, branch and `replaying`, the sha of the original commit being applied when it stopped on one) or merge (the commit being merged) in progress. With `include_ignored` the ignored files are listed too, apart from the entries and not counted in them (at most 200 listed; the full list goes to a file when there are more). |
| `switch` | `branch`: branch name (required) | Switches to the local branch, or, when only `origin` has it (as last fetched), creates a local branch tracking `origin/<branch>` and switches to that. git refuses when the switch would overwrite local changes; changes it does not touch are carried over. Returns the branch, its sha and upstream, and whether it was created. |
| `switch_to_pr` | `number`: pull request number (required) | Fetches `refs/pull/<number>/head` from `origin` and switches to it with `HEAD` detached; nothing is stored under a branch or remote-tracking ref. git refuses when the switch would overwrite local changes. Returns the sha and that `HEAD` is detached. |

Every tool answers with JSON. Unknown parameters and values outside the schema are refused before git runs.

## Safety rules

- The server works on one repository only, chosen at startup. No tool takes a repository path.
- No tool takes an option or extra-arguments parameter. Refs and paths are checked before git runs:
  - a ref is `HEAD`, `HEAD~N` (N from 1 to 100), a commit sha of 7 to 40 hex characters, or a name that follows the
    `git check-ref-format --allow-onelevel` rules (pseudo-refs such as `REBASE_HEAD`, `ORIG_HEAD`, `MERGE_HEAD` and
    `FETCH_HEAD` included) and does not start with `-`, and it must name a commit that exists;
  - paths must resolve inside the repository root, must not start with `-` or `:` (pathspec magic), must not contain
    glob characters, backslashes or control characters, and must not be inside `.git`; a work-tree path must also not
    go through a symlinked folder (a path read at a ref need not exist in the work tree, so only its text is checked).
    `grep`'s `paths` are checked the same way, except that they may contain the glob characters `*`, `?` and `[`.
- git is found on `PATH` and started by absolute path, never through a shell, with `-C <root>`, stdin closed, and the
  repository-locating `GIT_*` variables (such as `GIT_DIR` and `GIT_WORK_TREE`) removed from its environment.
  `--` comes before any path, and diffs never run external diff or textconv programs.
- The tools that change the repository never force anything, apart from `push` with `force_with_lease` and
  `delete_branch` with `allowRewrittenMerged` once its checks pass, and never take
  the repository root itself as a path (`add` uses `all` for the whole work tree):
  - `add` never adds an ignored file;
  - `mv` never replaces an existing file, folder or symlink;
  - `rm` refuses a file with changes that are not committed;
  - `restore`, `rm` and `apply` are marked destructive, since work-tree changes they overwrite cannot be got back;
  - `apply` takes the paths a patch touches from git's own reading of it, both the new and the old path of each file,
    refuses the patch when any of them is outside the repository or inside `.git`, refuses binary patches, and applies
    all of the patch or none of it;
  - `commit` and `amend_message` never skip the hooks or signing, never commit on `main`, `master`, `develop` or
    `release/*`, and pass the message to git in a private file, never on the command line; `amend_message` never
    changes a commit that has been pushed;
  - `push` only ever pushes the current branch to `origin`'s branch of the same name, with no tags and no submodules;
    it never skips the pre-push hook, never pushes `main`, `master`, `develop`, `release/*` or `origin`'s default
    branch, and forces only with a lease on `origin`'s branch as last fetched, never a plain force. It is marked
    destructive, since a push with the lease can replace commits on `origin`;
  - `switch`, `create_branch`, `switch_to_pr` and `fast_forward` only move `HEAD` with `git switch` or
    `git merge --ff-only`, never `git checkout`, `--force`, `--discard-changes` or an autostash, so git refuses rather
    than overwrite local changes; `create_branch` never creates `main`, `master`, `develop` or `release/*`;
  - `delete_branch` uses `git branch -d`, and `-D` only with `allowRewrittenMerged` once `git cherry` or
    `git merge-tree` has shown every change on the branch is already on `origin/main`. It never deletes `main`,
    `master`, `develop`, `release/*`, a branch checked out in any work tree or, without that check passing, one with
    commits on no remote-tracking branch, and never deletes a remote branch. It is marked destructive, since the local branch is gone once deleted;
  - `rebase_on_main` only rebases a branch that is where `origin`'s branch is (or that `origin` does not have), so it
    never rewrites commits `origin` lacks; it never rebases `main`, `master`, `develop` or `release/*`, never runs
    interactively, never autostashes or autosquashes, and never skips the hooks. git's editors are turned off for every
    command, so a rebase keeps each commit's message and plan as git prepared them;
  - `rebase_abort` is marked destructive, since resolutions made during the rebase are discarded;
  - the stash tools never drop or clear an entry: an entry leaves the stash only when `stash_pop` applies it without
    conflicts, and `stash_pop` names the entry by its number, never by text from the caller.
- Error messages are fixed text. When git itself fails, its error output is written to a file and only the file's path
  and git's exit code are returned.

## Configuration

| Variable | Default | Meaning |
| --- | --- | --- |
| `GIT_MCP_REPO_ROOT` | `/workspace/repo` when it exists, else the git root of the start directory | The repository to work on. Must be an absolute path when set; anything else is a startup error. Unset with neither fallback available is a startup error too. |
| `GIT_MCP_OUTPUT_DIR` | `$XDG_STATE_HOME/credfeto-git-mcp/output`, else `~/.local/state/credfeto-git-mcp/output`, else a new private folder in `$TMPDIR` | Where large output (full diffs and commit patches, large file content, long status, branch, file, tree, search match and staging change lists, git error output, commit hook output, push output) is written, along with the patch `apply` is given and the message `commit` and `amend_message` are given, each removed once git has read it. Each server process writes into its own `session-<random>` folder (mode 0700, files 0600), and each result replaces the previous one of the same kind. Session folders older than two days are removed at startup. Must be an absolute path when set. |
| `GIT_MCP_COMMIT_TIMEOUT_MINUTES` | `180` (3 hours) | How long, in whole minutes, `commit` and `amend_message` let git and the hooks run before stopping git and answering with `timedOut`. 180 is also the most allowed: a larger value is capped at 180, and a value that is not a positive whole number is ignored and the default used. |

When serving, the server writes one line to stderr naming the repository root and where it came from; stdout carries
only MCP traffic.

## Command line

```text
credfeto-git-mcp              serve MCP over stdio
credfeto-git-mcp --self-test  build the tools and find git, then exit 0 (or 1 with a reason on stderr)
credfeto-git-mcp --help       show the usage
```

## Registering the server

```json
{
  "mcpServers": {
    "git": {
      "command": "credfeto-git-mcp",
      "env": { "GIT_MCP_REPO_ROOT": "/workspace/repo" }
    }
  }
}
```

## Changelog

View [changelog][changelog].

## Contributing

See [contributing guidelines][contributing].

## Security

See [security policy][security].

## Licence

This project is licensed under the [MIT Licence][licence].

[changelog]: CHANGELOG.md
[contributing]: CONTRIBUTING.md
[licence]: LICENSE
[pre-release-img]: https://github.com/credfeto/credfeto-git-mcp/actions/workflows/build-and-publish-pre-release.yml/badge.svg
[pre-release]: https://github.com/credfeto/credfeto-git-mcp/actions/workflows/build-and-publish-pre-release.yml
[release-img]: https://github.com/credfeto/credfeto-git-mcp/actions/workflows/build-and-publish-release.yml/badge.svg
[release]: https://github.com/credfeto/credfeto-git-mcp/actions/workflows/build-and-publish-release.yml
[security]: SECURITY.md
