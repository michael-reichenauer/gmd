# CLAUDE.md

Guidance for Claude Code when working in this repository.

## What this is

**Gmd** is a cross-platform console-UI (TUI) Git client written in C# / .NET 11, built on
[Terminal.Gui](https://github.com/tui-cs/Terminal.Gui) 2.x. Its distinguishing feature is
*interactive branch visibility*: the user chooses which branches are shown in the commit
graph, so a clean log is achieved without rebasing or squashing.

Gmd shells out to the `git` CLI — there is no libgit2/LibGit2Sharp dependency. All git
knowledge lives in `gmd/Git/`, and everything the user sees that git itself does not provide
(which branch a commit belongs to, branch hierarchy) is *inferred* in `gmd/Server/…/Augmented/`.

## Commands

```bash
scripts/run [args]     # dotnet run --project gmd/gmd.csproj -- "$@"
scripts/test [args]    # dotnet test gmd.slnx "$@": gmdTest and gmdE2eTest (~1 min with the build)
                       #   --filter "TestCategory!=Integration"  fast tests only (a few seconds)
                       #   --filter "TestCategory=E2e"           the tmux end-to-end UI tests (~55 s)
                       #   --stress   the end-to-end tier on two CPUs, loaded as CI is, to find flaky tests
scripts/build          # full release: test + package audit + publish all platforms into artifacts/
scripts/build -l       # linux only (x64 and arm64; much faster — use this for local verification)
scripts/log            # tail the runtime log with lnav (~/gmd.log)
scripts/updatepackages # list outdated NuGet packages; -u non-major upgrades, -m incl. major
scripts/installtools   # devcontainer setup: tools, dotnet local tools
scripts/cloud-setup    # a fresh Ubuntu 24.04 machine, e.g. a cloud session: the toolchain (see Cloud sessions)
scripts/installagg <bin> <fonts> # agg and its fonts, for scripts/demo (installtools and cloud-setup run it)
scripts/demo           # re-record the README's animation and log pictures in gmd/doc/ (~30 s; tmux + agg)
scripts/brewformula <v> # the Homebrew formula of release <v>, which CI pushes to the tap
scripts/changelog unreleased # the notes of the next release in CHANGELOG.md, as the Release workflow reads them
scripts/downloads report <dir> # release downloads per platform and week, from the snapshots the Downloads
                       #   workflow keeps on the branch 'stats' (git worktree add <dir> origin/stats)
```

`gh` (the GitHub CLI) is in the dev container, a feature of `devcontainer.json` with its login kept
in a volume, so a failed CI run is read with `gh run list` and `gh run view <id> --log-failed`; if it
says it is not logged in, the user runs `gh auth login` once.

Each script runs at the repository root, wherever it is started from, so `scripts/run` opens this
repository (`-d <folder>` opens another). Faster inner loop for verification: `dotnet build gmd.slnx`
and `scripts/test`.

### Running the TUI from a non-interactive shell

gmd is a full-screen terminal app, so it needs a pty: started from a shell with no terminal it will
not run at all. tmux is the way in — it parses the escape sequences and keeps a screen model, so
`capture-pane` hands back the rendered screen as plain text, which is what makes it assertable.
Installed with the dev container (`postCreateCommand`), and by `scripts/cloud-setup` in a cloud session.

```bash
tmux new-session -d -s gmd -x 120 -y 40 -c /path/to/some/repo  gmd/bin/Debug/net11.0/gmd
until tmux capture-pane -t gmd -p | grep -q "uncommitted"; do sleep 1; done  # wait, never sleep blind
tmux capture-pane -t gmd -p        # the rendered screen, as the user sees it
tmux capture-pane -t gmd -p -e     # ... with the colors kept as ANSI
tmux send-keys -t gmd d            # press a key; Escape is `tmux send-keys -t gmd Escape`
tmux kill-session -t gmd
```

Always drive the *built binary* (`gmd/bin/Debug/net11.0/gmd`), not `scripts/run` — `dotnet run`
wraps the app in a second process, so the pid you measure or kill is the wrong one. Never point it
at this working tree; use a throwaway repo, exactly as `TempRepo` does.

**Redirect `HOME` whenever you start gmd yourself.** A gmd run does not merely read the developer's
home: it *writes* `~/.gmdconfig` (the git version, and the opened repo into `RecentFolders`) and
**appends to `~/gmd.log`**, rotating it to `gmd.1.log` and `gmd.2.log` past 1 MB. Neither path can be redirected — `ConfigService` and `LogFile` both
anchor on `SpecialFolder.UserProfile` with no override — so `HOME` is the only lever, and on Unix
it also isolates `~/.gitconfig` from the git commands gmd runs. Seed `{"CheckUpdates": false}` into
that config as well. The built binary *is* a dev instance — `Build.IsDevInstance()` asks whether
its assembly is a file, `gmd.dll`, where a release is a single file with the assembly inside it (not
the command line, where .NET 11 no longer puts the assembly when the apphost starts it) — so it never starts the regular update check, but the start page and saving the Config dialog
still call the GitHub releases API (`Updater.CheckUpdateAvailableAsync` skips only the `dotnet`
host). Being a dev instance also means it never reports an update, so ⇓ in the application bar and
the release menu items cannot be seen with it; a published single-file build
(`dotnet publish -r <rid> -p:PublishSingleFile=true`) is not one.

`script -qfc "stty rows 45 cols 140; <cmd>" /dev/null` is the fallback when tmux is missing: a pty,
but only the raw byte stream, which is redraw *traffic* rather than a screen and so is poor to
assert on. Fine for "does it start and not crash", and for measuring CPU — which needs the delta of
`utime+stime` from `/proc/<pid>/stat` over a window, since `ps %cpu` averages over the whole process
lifetime and hides a spin that starts late.

All of the above is packaged as `TmuxSession` (`gmdE2eTest/Fixtures/`) and driven by the tests in
`gmdE2eTest/Cui/` — see the Testing section.

There are `.bat` equivalents for Windows (`scripts/build.bat`, `run.bat`, `log.bat`) — keep them
in sync when changing the shell scripts. Linux/macOS are the primary targets; the Windows scripts
exist mainly for debugging Windows-specific behavior. `scripts/demo` has none, since it drives gmd
through tmux, as the end-to-end tests do.

Runtime log: `~/gmd.log`. Log with `Log.Info/Warn/Error/Debug/Exception` (`gmd.Utils.Logging`,
already a global using). The TUI owns stdout, so **never use `Console.WriteLine` for
diagnostics** — only `ProgramCommands` (pre-UI command-line handling) prints to the console.

## Cloud sessions

Claude Code on the web (claude.ai/code and the mobile apps) runs a session in a fresh Ubuntu 24.04
VM, x86_64 and as root, with the repo cloned at `/home/user/gmd` and without the devcontainer.
Nothing under `~/.claude` is there, no memory and no user settings: what a session needs to know is
in this file and in `.claude/rules/`. The SessionStart hook in `.claude/settings.json` runs
`scripts/cloud-setup --hook`, which does nothing unless `CLAUDE_CODE_REMOTE=true`. It installs the
SDK that `global.json` pins, with its .NET 11 runtime, into `/usr/share/dotnet`, tmux, ICU and
ssh-keygen from apt, and agg with its fonts (`scripts/installagg`), then restores the dotnet tools
and the NuGet packages, so that `scripts/test` (both tiers), `scripts/build -l` and `scripts/demo`
work as they do locally. Its one-line result is in the session's context, and its log in
`/tmp/cloud-setup.log`. The environment's own setup script (claude.ai, the environment's settings;
its text is in the header of `scripts/cloud-setup`) runs the same script before the session starts,
so the toolchain is in the environment's snapshot and the hook only checks it, in seconds. As root,
the few tests of a file that cannot be written are inconclusive, and say why. On the VM's 4 cores the
end-to-end tier takes about 5 minutes, as on CI's runner, rather than the devcontainer's minute:
that is no sign of trouble.

- A setup that failed on a download means the environment's network allowlist lacks a host: tell
  the user which. It needs Custom access, the Trusted defaults plus `builds.dotnet.microsoft.com`,
  `ci.dot.net` and `aka.ms` (dotnet-install.sh), `crl3.digicert.com`, `crl4.digicert.com` and
  `www.microsoft.com` (the revocation checks of NuGet's package signatures), and
  `release-assets.githubusercontent.com` (where GitHub serves agg and the fonts from). .NET's
  telemetry (`*.applicationinsights.azure.com`, `169.254.169.254`) can stay blocked.
- A session started on `dev` or `main` first creates a branch of its own, `mr/<topic>` or `claude/<topic>`, and works
  there. The GitHub proxy does not restrict which branches a push updates, so this rule is the only
  guard of `dev` and `main`: they move only through merges, when the user asks for one, and the
  Release workflow (`.claude/rules/workflow.md`). Push the branch at the end of each turn or larger
  step, since an idle VM is reclaimed and the push is how the work reaches the user; not after every
  small commit, since each push runs CI.
- The user is on a phone or a tablet then, so a rendered screenshot is the review of UI work
  (`.claude/rules/workflow.md`, "Showing UI work").

## Architecture

`docs/ARCHITECTURE.md` is the overview, with a diagram per view; keep it current as
`.claude/rules/workflow.md` ("The architecture document") says. What follows is the detail.

Strictly layered, top calls down. Each layer has a public `IXxx` interface and a `Private/`
folder holding the implementation:

```
gmd/Cui/           Terminal.Gui views, dialogs, menus, graph rendering
    ↓ IServer
gmd/Server/        Repo model the UI consumes (view repo = filtered/shown subset)
    ↓ IAugmentedService (reads), IBranchWriteService, ICommitRewriteService, IUndoService, IDeletedBranchService
gmd/Server/Private/Augmented/   Infers commit→branch assignment + branch hierarchy; the writes that need it
    ↓ IGit
gmd/Git/           One service per git area (log, branch, status, diff, blame, conflict, remote…)
    ↓ ICmd
gmd/Utils/Cmd.cs   Process launcher for the `git` executable
```

Beside the layers: `gmd/Common/` holds the config (`Config`, `ConfigService`, `RepoConfig`) and
`Spelling/`; the command line is `gmd/ProgramCommands.cs`, beside `Program.cs` and above the layers
as it is, since it runs the updater and the web log export; `gmd/Installation/` is the self-updater:
`Updater` decides when, `GitHubReleases` reads the releases, `ReleaseChoice` picks the release and
the binary for this platform, and `BinaryInstaller` downloads it, checks it and swaps it in.
`PackageManager` tells a gmd that a package manager installed by where its binary is (Homebrew's
`Cellar/gmd/<version>/bin`), and the updater then leaves updating it to that, saying the command. It
knows winget's folder too, from a winget package that was submitted once and left out.

Key types and flow:

- `gmd/Server/Repo.cs` — the immutable `record Repo` the UI renders. Holds `AllCommits`/
  `AllBranches` plus the `ViewCommits`/`ViewBranches` subset the user chose to show, and
  `CommitById`/`BranchByName` lookups. `Repo.UncommittedId`, `TruncatedLogCommitId` and
  `EmptyRepoCommitId` are sentinel all-`0`/`f`/`e` SHAs — check for them when touching commit code.
- `gmd/Server/Private/Server.cs` — the `IServer` facade. Reads go to `AugmentedService` and then
  `ViewRepoCreator`; writes go to git, or, when they need the inferred model to work out what to
  run, to the write services of the augmented layer (`BranchWriteService`, `CommitRewriteService`,
  `UndoService`, `DeletedBranchService`). Every write the user asks for runs in `Server.Paused`,
  which pauses the file monitor; the background fetch does not. `GitConverter` turns git's records
  into the server's. Which branches deleted on origin were squash or rebase merged there, which git
  does not count merged, is `MergedBranchService`: a `git merge-tree` per branch, so read after the
  repo is shown, as the other worktrees' changes are, and kept for the session (`Repo.MergedOnOrigin`).
- `Augmented/Private/BranchStructureService.cs` — the heart of the product, and the most subtle
  code in the repo. `DetermineCommitBranches` is only the pipeline: set branch tips → link
  parents/children → assign branches to commits → build hierarchy → find root branch → compute
  ancestors. Each stage is its own class, so start from the pipeline and follow the call:
  - `CommitGraphService` — the first two stages, which make the commit graph traversable.
  - `CommitBranchService` — assigns a branch to every commit. `DetermineCommitBranch` is an
    ordered chain of rules where the order *is* the strength of the evidence; the rules
    themselves are `CommitBranchRules`, and `BranchFactory` / `BranchAmbiguity` are what they
    call when a branch has to be invented or a commit given up on as ambiguous. The reflog is
    evidence too: `ReflogWitness` turns it into where commits were made and branches started, which
    decides right after the main branch rule and is kept in the metadata (`MetaData.SetWitnessed`),
    and into the names of the deleted branches no merge subject names, from HEAD's checkouts and the
    merges' own entries (`CommitBranchRules.DeletedBranchName`), kept there too.
    `CommitGraphService` also swaps the parents of pull merges and foxtrot merges; the server
    `Commit.IsParentsSwapped` says so, for the commands that need git's order.
  - `BranchHierarchyService` — the last three stages, which relate the branches to each other.

  Merge-commit subjects are parsed by `BranchNameService` to recover branch names git has
  forgotten. Treat all of this as high-risk: change it only with tests, and preserve the
  pipeline comments. The bar these files are held to is a before/after comparison over a real
  repo's history, not just a green suite — see the findings in `.notes/MODERNIZATION.md`.
  `InferenceDumpTest` makes that comparison: it writes what the inference decided for every commit
  of a repo (branch, the rule that decided it, ambiguity), plus how often it agrees with the reflog
  and with the merge subjects, and two dumps are compared with `diff`. Dump a frozen copy (a copied `.git` keeps the reflog):
  `GMD_INFER_REPO=<repo> GMD_INFER_OUT=<file> dotnet test gmdTest/gmdTest.csproj --filter InferenceDump`.
  Several repos with different workflows are worth it (git-flow, GitHub pull requests, local pull
  merges, git's own topic branches); a `--filter=blob:none --no-checkout` clone is enough and quick. A change made for speed
  has `RefreshTimingTest` (`GMD_PERF_REPO=<repo> GMD_PERF_OUT=<file>`, `--filter RefreshTiming`),
  which times each stage of a refresh and writes what the view repos hold to `<file>.view`, for the
  same before/after `diff`.
- The reflog is read for four more things, none of which touch the inference: Undo, the last
  change of each local branch from its own reflog (`ReflogSteps`, `Repo.UndoSteps`, with gmd's own
  record of a squash and of an undo in `RepoConfig.UndoSteps`); Recover Lost Commits, the commits
  no ref reaches (`LostWorkFinder`, read only when asked); and a force push on origin, from the
  reflogs of the remote branches whose local branches have commits not pushed (`RemoteRewrites`,
  `Repo.RemoteRewrites`); and its mirror, a branch rewritten here after it was pushed, e.g. squashed,
  from the branch's own (`LocalRewrites`, `Repo.LocalRewrites`), which needs a force push, not a
  pull. A deleted branch is the one thing the reflog cannot bring back, since git
  deletes the branch's reflog with it, so gmd records each branch it deletes itself
  (`RepoConfig.DeletedBranches`, `DeletedBranchRecords`), which Restore Deleted Branch restores from.
  Nor can it bring back what a discard throws away, uncommitted changes, which git never had, or a
  stash dropped: `Server/Private/DiscardedChanges.cs` keeps them, the working tree before and after
  each discard as commits on `refs/gmd/discarded`, whose reflog keeps them for git's 30 days, which
  Restore Discarded Changes puts back (`SnapshotService` in the git layer).
- `Augmented/Private/MetaDataService.cs` — keeps the branches the user set by hand, and what the
  reflog decided, in `.git/gmd-metadata.json` (`MetaDataFile`), never in the repository: an older
  gmd kept it as the ref `refs/gmd-metadata-key-value/data`, read until the first write moves it.
  With the shared branch structure on (`RepoConfig.SyncMetaData`, off by default) the entries for
  commits origin has, and only those (`IGit.GetIdsOnOriginAsync`), are pushed under that ref after a
  branch push, and origin's is fetched into `refs/gmd-metadata-key-value-origin/data` and merged.
  The README's "What Gmd Stores and Sends" lists everything gmd writes; keep it complete.
- `Cui/` is grouped by feature, a namespace per folder: `RepoView/` (the log), `Diff/`, `Blame/`,
  `Conflict/`, `Start/`, `Graphs/`, `Commits/` (the commit, amend, squash and stash dialogs and the
  details pane), `Branches/`, `Tags/`, `Recovery/` (Recover Lost Commits, Restore Deleted Branch),
  `Worktrees/`, `Login/` and `WebLog/` (the log as a web page, `gmd --web-log`, which the Branch graph
  workflow publishes to GitHub Pages), with `Common/` for the widgets and services they share and `App/` for
  the parts of the shell the views use (`ApplicationBar`, About, Config, Update, the help page, the log view).
  `MainView`, which puts the views together, is alone in `Cui/` itself. The folders depend on each
  other one way only, from `RepoView/` down to `Common/`, with no cycle: keep it so, since a type in
  `gmd.Cui` is in scope in every folder below it without a using, so nothing else goes there. A
  folder that would be named as a type is named in the plural, `Graphs/`: a namespace
  `gmd.Cui.Graph` would hide the `Graph` type from every namespace below `gmd.Cui`.
- `Cui/Common/` — what the features share, in six namespaces, a folder each but the toolkit, which
  use one another one way only. On top, the two that know the repo, the server's model and the git
  layer's value types: `Domain/` (`Confirm`, `BranchColorService`, `ChangedFileText`,
  `OperationText`, `LeftOutLines`, `RefNameValidation`, `ForcePush`) and `Browse/` (the file and
  folder browse dialogs with their trees, finders and rows), which may use `Domain/`. Then the
  toolkit, `Common/` itself: `UI` and the main loop, `UIDialog` with its inputs, `MessageDlg`,
  `ListDlg`, the menus, the status line, the key hints and the spelling input, which are one cycle
  (`UI` shows a `MessageDlg`, a `DialogView` as a `UIDialog` is, which run through `UI`, and the
  inputs of a `UIDialog` open a `Menu`, a `UIDialog` too), so they stay one namespace. Below it `Content/` (`ContentView` and its index math) and `Code/` (the code
  grammars), beside each other, and at the bottom `Drawing/` (`Text`, `Color`, `ColorSchemes`,
  `TextWidth`, `RowSearch`, `LineWords`, `CodeSpan`). `CommonLayerTest` checks the direction in the
  compiled code, and that only `Domain/` and `Browse/` name a type of the server or of git, so the
  toolkit stays one for any app. A file using `Text` or `Color` has `using gmd.Cui.Common.Drawing;`;
  where it has `using Terminal.Gui.Drawing;` too and names `Color`, that is both, and an alias says which
  (`using Color = gmd.Cui.Common.Drawing.Color;`).
- `Cui/Start/` — the start page, shown in place of the log until a repo is opened: when gmd is
  started outside one, or with `-m`. `StartRepos` is what it lists, the recent repos and those in the
  start folder, read off the disk with no git process (`GitDir.IsRoot`); `StartRows` lays it out and
  is the index math of its items; `StartView` is the view, its keys and its actions. It is not a
  modal dialog: `MainView` hides the log and shows the page, a dialog opens over it, and a repo that
  fails to open leaves it there. Its keys go on the log view's key-hint line
  (`IRepoView.SetStartPage`).
- `Cui/RepoView/` — the log view, in four namespaces, a folder each, which use one another one way
  only: the view itself in `RepoView/` (`RepoView`, its input, its writer, its keys), then `Menus/`
  (the `*Menu.cs`), then `Commands/` (the `*Commands` classes and `CommandContext`), and at the bottom
  `Model/`: what they all decide and say with, with no view (`Why`, `CommitRewrite`, `ForcePushes`,
  `HiddenNews`, ...), and the shown repo as they see it, `IRepoSnapshot`. The view is an interface
  per user, each beside that user: `IRepoView`, above the class, is what `MainView` uses,
  `ICommandView` in `Commands/` what the commands and the menus use, there and not above the class
  since the view would otherwise use the commands and they the view, and `IRepoSnapshotHost` and
  `IRepoViewInputHost` what its snapshots and its input read from it. `RepoViewLayerTest` checks
  the direction in the compiled code, which the compiler does not: a type of `gmd.Cui.RepoView` is
  in scope in the three below it.
  `RepoView.cs` is the main log view, i.e. reading and refreshing the shown repo
  and drawing it. `IRepoSnapshot` is the shown repo at one moment: the server's view repo (the
  `Repo` of the branches shown, which `ViewRepoCreator` makes) with its graph and the cursor's row,
  replaced at every refresh, show and hide; the menus are made with each one.
  What the user does to it is split off: `RepoViewInput.cs` holds every key and mouse button plus
  the handlers they dispatch through, and `Hoover.cs` holds which branch the pointer or cursor is
  on — what most keys act on — as state and index math with no view, so it is unit testable.
  `KeyHints.cs` decides the key-hint line at the bottom, the keys that do something where the
  cursor is, again with no view; `KeyHintBar` draws it, with the layout of `KeyHintLine` (both in
  `Cui/Common/`). The diff, blame and conflict views and the start page have a `KeyHintBar` of their
  own, with the hints beside them (`DiffHints`, `BlameHints`, `ConflictHints`, `StartHints`). A key
  whose meaning depends on where the cursor is (`e`, `⇧e`, `s`, `p`, `u`, `d`, `b`, `h`, `g`, Ctrl-C) is decided in
  `LogKeys`, which says what its hint is or why it does nothing, and the keys and the hints both
  ask it; for any other key, when its behavior changes, check the hint for it.
  Commands are grouped by area (`RepoCommands`, `BranchCommands`, `BranchCreateCommands`,
  `BranchPushPullCommands`, `CommitCommands`, `UndoCommands`, `WebCommands`, `WorktreeCommands`),
  made once with the view and sharing a `CommandContext`: the repo shown now, the view, the server,
  the status line, the other command classes, and `Do`, which runs a command in the background
  with the snapshot as it starts (`Do(async repo => …)`). A command never keeps a
  snapshot beyond that, so it acts on what is shown when it runs. Menus are in `Menus/*Menu.cs`.
  A menu item that can be greyed out gives the reason with `whyNot:` (`MenuItem.WhyNot`, the shared
  reasons in `Model/Why.cs`), which is said on the status line when it is picked anyway, by a click or
  its key. Keys are written as typed: a menu shortcut is `"c"` for the c key and `"⇧p"` for P, as the
  key-hint line writes it, and so are the keys named in status messages and in the reasons a greyed
  out item gives; the help and the README write `Shift-P` in their text. Item names are
  plain, with no slashes, and end in " ..." only when the item asks for something before it runs.
- `Cui/Graphs/` — `GraphCreator`, `Graph` and `GraphWriter` turn a `Repo` into the drawn
  branch graph. A branch's color is `BranchColorService`'s (`Cui/Common/Domain/`): picked the first time
  gmd sees the branch, unlike its parent's and its siblings' (`BranchColorPicker`), and remembered in
  the repo config, the colors of branches gone forgotten, so that nothing done around a branch, a
  show, a push, a sibling squash merged away, changes its color. Keep it so: the user relies on it.
- `Cui/Common/Content/ContentView.cs` — the scrollable list of rows nearly every view is drawn in (log,
  diff, blame, conflict, menus, dialogs). Rows are either handed to the constructor or fetched while
  drawing through a `GetContentCallback`, so a large repo is never materialized as text. Such a
  view learns how many rows there are only as it draws, so whoever makes its rows anew calls
  `SetTotalCount` before putting the cursor on one, or it is scrolled to within the old count. A view
  opened at a row has no height to scroll by until it is laid out, so it puts the cursor there with
  `WhenSized`, which waits for that. `TopRow`
  draws a row above them from the first one shown, in the same draw (the diff's breadcrumb): a view
  of its own beside it would be redrawn only on the next key. Where it is
  scrolled to (`ContentScroll.cs`) and what is selected (`ContentSelection.cs`) are index math with
  no view, so they are unit testable — keep new logic there rather than in the view.
- `Cui/Common/UIDialog.cs` — builds a dialog from the custom views beside it (`UILabel`,
  `UITextField`, `UITextView`, `UIComboTextField`, `UIButton`, `UICheckBox`, `UIChoice`, `BorderView`) and runs it
  modally in a `DialogView`, gmd's own frame, title and buttons rather than Terminal.Gui's `Dialog`,
  whose look and default button logic are its own; message boxes (`MessageDlg`) are built on it too.
  Enter presses the default button, Alt and a button's hot letter that button. `ListDlg` is
  the dialog of a list to pick a row from, with a button and a key per action (Worktrees, Recover
  Lost Commits, Restore Deleted Branch, Delete Merged Branches, Tags); the rows are drawn by a `*Rows` class beside the dialog.
- Spell checking of the commit message inputs (commit, squash). `Common/Spelling/SpellChecker` is
  WeCantSpell.Hunspell over the SCOWL en_US dictionary embedded from `gmd/doc/spelling/` (or the
  user's own, `Config.SpellDictionary`; added words go to `Config.SpellWords`), and `SpellScanner`
  decides which words of a line are prose worth looking up, skipping identifiers, paths and shas.
  The input side is in `Cui/Common/`: `SpellSpans` (caret and word index math), `SpellHint` (the
  frame edge saying how many words are misspelled), `Typing` (leaves the word being typed alone
  until a one second pause) and `TextContextMenu` (the right-click menu, suggestions first), with
  `UITextField` / `UITextView` as the callers.
- `Utils/ClipboardService.cs` — copying, which has no one answer: a chain of writers tried in order,
  first one that works wins (`pbcopy`; `wl-copy`/`xclip`/`xsel`, each only when its display server
  is actually there; `clip.exe`; `WindowsClipboard.cs`), falling back to OSC 52
  (`TerminalClipboard.cs`) — the only one that reaches the clipboard over ssh or from a container.
  Tools get the text through `ICmd.CommandWithStdin`, which unlike `Command` never waits for the
  child's output streams: `xclip` and friends fork a helper that inherits them and would otherwise
  hang gmd (dotnet/runtime#27128). A copy that fails must say so at the call site.
- `Utils/BrowserService.cs` — opening a web page, the same shape: `$BROWSER` first (VS Code sets it
  over ssh and in a container), then the platform's opener, each started with `ICmd.StartAsync`,
  which waits a moment for a failure but never for the program to end, and never kills it, since it
  may be the browser itself. With no way to open one, the caller copies the link instead.
  `Git/WebLinks.cs` turns the remote's URL into the pages of the service hosting it.

### The three side views: diff, blame, conflict

Each is its own folder under `Cui/`, and each splits the same way: the view drives Terminal.Gui, and
everything that is layout or decision-making sits beside it as a plain class with no view, so it is
unit testable — `*Rows`, `*Columns`, `ConflictResolution`. Each runs through `UI.RunDialog`, which
makes it modal, so a key it does not handle does nothing rather than reaching the log view below;
register a letter with `RegisterLetterHandler`, which takes both cases, as its menu writes it.

- **`Cui/Diff/`** — `DiffRowService` turns a `CommitDiff` into `DiffRows`, a changed line's words
  compared with `LineWords` (in `Cui/Common/Drawing`, as the resolver's `SideChanges` uses it too; the two
  are the only users of DiffPlex), marked only where the two lines are mostly alike. A change's removed and added lines are paired by position, never by likeness: `FilePatch`
  pairs them the same way, and that is what decides where a line kept ends up when part of a change
  is committed or discarded, so the view would otherwise show one file and commit another. The rows
  are side by side, or in one column (`isOneColumn`) on a narrow view, and `DiffFileList` is the list
  of files drawn beside a wide diff. `DiffSyntax` colors the code of the rows as they are drawn, each
  side of a file line after line, a hunk starting afresh: the grammars are TextMateSharp's
  (`Cui/Common/Code/CodeGrammars`, the scopes turned into gmd's colors by `CodeScopes`), whose regular
  expressions run on a native library a release embeds and `OnigurumaLibrary` writes out and loads,
  rather than the .NET host's extraction, which can stop gmd from starting. Nothing is colored
  wherever it cannot be loaded, nor in the 16 colors.
  `DiffContext` holds the `--unified=<n>` steps of the `+`/`-` keys, 15 lines from 6, and whether
  a file's hunks are the whole of it, which git does not say; `WholeFile`, which the menu shows, is
  a context larger than any file, since git has no "all". `DiffSource` is what the view is given
  rather than a commit id: it is opened from six places using five different git commands, and
  assuming an id is why refreshing a stash, a range or a file history diff fetched the wrong thing.
  It holds how to read the diff again (`DiffReload`), and what the view may do with it: step the
  context (not a line history, `git log -L`), and commit and discard (the log's uncommitted diff
  alone, not blame's), and, for a diff of no commit, what its two sides are (`Sides`), which `b`
  blames a line in (`DiffBlameTarget`). What a diff is read with is `Git.DiffOptions`, the context and whether
  whitespace is left out (`w`); git then leaves out a file of whitespace changes alone, which
  `DiffWhitespace` puts back, listed with no lines.
- **`Cui/Blame/`** — `BlameRowService` turns a `Server.Blame` into `BlameRows`, aggregating consecutive
  lines from one commit into the runs the gutter bracket draws. `BlameColumns` is the gutter width
  math, and steps detail down as the terminal narrows. The diff and the blame open each other: `b` in
  a diff blames the file at the cursor's commit and line, through `IDiffBlame` (`Diff/` cannot name
  `Blame/`, which is above it), and `⇧l` in the blame shows the file's history at the line's commit;
  each is a modal view on top of the other, which `Esc` closes back to it. `BlameSyntax` colors the
  code with the diff's grammars, the whole file from its top rather than hunk by hunk
  (`Cui/Common/Code/CodeLines`), under the same `ColorCode` setting; both draw the spans with
  `Text.WithCode`, which leaves text in any color but white alone, so an uncommitted line stays
  bright yellow.
- **`Cui/Conflict/`** — the two/three-pane resolver. `ConflictResolution` holds what the user decided
  per hunk; it never builds file text, the decisions go back down to be applied. `SideChanges` is a
  side as its change against the common ancestor, which the resolver reads as the file opens, and
  `ConflictCombine` both sides' changes in one where they touch other words, taken as text written
  by hand. The result pane below is the file as it will be saved, which goes along with the cursor:
  `ConflictResult.RangeOf` is where the cursor's line or conflict is in it. `e` types a conflict in
  the result pane, a `UITextView` laid over its rows, which `ConflictTyping` places. `ConflictSyntax`
  colors the code as the blame does (`CodeLines`), each side as its version of the whole file, a
  pane's line found by the number its gutter shows (`ConflictRow.Lines`), and the result as it will be
  saved, which keeps the colors of its lines above the first that changed as it is made anew with
  each decision and key typed (`ConflictResult.Code`). `ConflictWorkspace` is what opens it: it runs the resolver over every conflicted file of
  the operation, one after the other, from the conflict box, the repo menu and the diff's Enter, and
  asks to commit or continue once none is left, which the caller does. It is one view for them all:
  as a file ends, how (`ConflictOutcome`) is handed to the workspace, which says the file to open in
  it next (`ConflictNext`), since a view per file showed the log between them while git read the
  next one. `ConflictFileList` is the list of files beside it, whose arrows show the file they
  select, and `ConflictDecisions` the decisions not saved of the files left, kept for going back to
  them and asked about as the resolver closes.
  `IConflictView.Show`
  is deliberately **synchronous** — the main loop's `SynchronizationContext` (`MainLoopQueue`) posts an
  await's continuation to the main loop, so awaiting there would deadlock rather than merely stall — which is
  why the caller (`ConflictWorkspace`) loads the file.

Below the UI, `Git/ConflictFile.cs` is the model (a `FileLine` keeps its own terminator, so a file
round trips byte for byte however it is written), `ConflictParser` parses and re-emits it, and
`ConflictService` runs the git side — abort / continue / skip a stopped merge, rebase, cherry-pick,
revert or am. The parser's invariant is `ToText(Parse(x)) == x` byte for byte, for every shape a file
can have (mixed line endings, no final newline, a BOM, all three conflict styles); everything the
resolver writes goes through it, so that identity is what stops resolving one conflict from
rewriting the rest of the file.

Committing or discarding part of a file rests on the same idea. `Git/FilePatch.cs` is the patch of
one file, which `PatchParser` reads and `ToText` writes back byte for byte (the same invariant), and of which
`ForApply` and `ForReverseApply` make the patch of the chosen lines alone, a change's removed and
added lines paired as the diff view pairs them. `PatchService` reads a file's uncommitted patch
(written by git to a file, `--output`, since `Cmd` trims and decodes; anything not UTF-8 is refused)
and applies a patch with `git apply`, to an index or in reverse to the working tree; a renamed
file's patch is of both its paths, a rename, found as the uncommitted diff finds it. The diff the
view shows cannot be used for it: its parser drops the line saying a file has no final newline.
`PatchIntegrationTest` applies every choice of a file's changes with git and holds the result to a
model of the whole file. The diff view's `u` discards the change the cursor is on or the lines
selected (`DiffLines`), which `Server.DiscardLinesAsync` finds in the patch read again
(`ChosenLines`, by version, number and text) before taking them back; its `x` leaves them out of
the next commit (`LeftOutLines`, for the session), which `Server.CommitLinesAsync` commits the rest
of through an index of HEAD (`PatchService.CommitPatchesAsync`), the working tree never written.

Layering note: the arrow is clean — nothing below `gmd/Cui/` references it, and nothing below
`gmd/Cui/` references Terminal.Gui (`gmd/Program.cs`, the entry point, does — it is the composition
root, above the layers). Downwards, the UI reaches git only through `IServer`: it may use the git
layer's value types and helpers (`WebLinks`, `RefName`, `GitDir`, `DiffOptions`, `ConflictError`, …),
never `IGit` or the implementation of the git layer or the server, which `CuiLayerTest` checks in the
compiled code. The one thing a lower layer needs from the UI is its main loop, and that
goes through `IMainThread` (`gmd/Utils/IMainThread.cs`): `Post` to raise an event on the UI thread,
`RunPeriodically` for a timer, implemented by `MainThread` (`Cui/Common/`) over `UI`. `FileMonitor`
is its only user. Keep it that way: if a lower layer needs something else from the UI, widen that
interface rather than reaching up. The updater, which installs a new version in the background,
tells its caller through a callback (`IUpdater.StartCheckUpdatesRegularly`), and the log view says it.

The same holds between all the top-level namespaces, which `NamespaceLayerTest` checks in the
compiled code: `gmd` itself (`Program`, `ProgramCommands`) may use them all, `Cui` those below it,
`Server` uses `Git`, `Common` and `Utils`, `Installation` uses `Common` and `Utils`, `Common` uses
`Utils` and the git layer's `GitDir`, and `Git` and `Utils` use nothing above them, so there is no
cycle. A constant is compiled into its user, where the test cannot see it, which is why the version
numbers are in `Build` (`gmd.Utils`) and not in `Program`.

`gmd.Git` goes further: it is meant to stay a general git library, one that could be a library of
its own. It uses nothing of gmd but itself and `gmd.Utils` (`Result`, `Cmd`, `Log` and small
helpers), and knows nothing of the app: no UI wording or keys (a failed login says what failed, and
`Cui/Login/LoginAdvice.cs` what to do about it), no server ids (blame gives git's id of an uncommitted line,
and `GitConverter` gmd's), no state of the app's (the current author is read with the repo).
`GitNamespaceTest` reads the compiled code and fails if a type of `gmd.Git` names any other type of
gmd or a package's. Its records are not shared with `gmd/Server/Repo.cs`, though several are copies:
`Server/Private/GitConverter.cs` is the boundary between git's model and gmd's, every git record
converted there, so app-shaped members stay out of the git layer and a change in it does not ripple
up into the UI.

### Dependency injection

Autofac, configured in `gmd/Utils/DependencyInjection.cs`. `RegisterAllAssemblyTypes()`
scans the whole assembly and registers every type `AsSelf().AsImplementedInterfaces()`.
Consequences to remember:

- **New classes are auto-registered** — no registration code to write. Add a constructor
  that takes the interfaces you need.
- Mark a type `[SingleInstance]` (the attribute in `DependencyInjection.cs`) for singletons.
  Services holding state or events (`Git`, `Server`, `AugmentedService`, `Config`) do. Everything
  else is a new instance per consumer, so a stateful type several classes share (`BranchNameService`,
  whose parse cache three pipeline stages read) silently becomes one copy each unless it is marked —
  and `RepoBuilder` wires such classes by hand, so the tests do not catch it.
- Internal and non-public constructors are found via a custom `DefaultConstructorFinder`,
  so `internal` constructors are fine.
- Because registration is by convention, a type implementing an interface that already has
  an implementation will silently take over the resolution — check for an existing
  implementer before adding one.

## Conventions

### Errors: `Result` / `Result<T>`, a union matched on its case types; not exceptions

`gmd/Utils/Result.cs` defines the result type every fallible operation returns: `Result<T>` is a union
of the value `T` and an `Error`, and `Result` one of `Success` and `Error`. Both are custom unions in the
C# 15 sense (`[Union]`, a constructor per case type, an `object? Value`), so a `switch` over one is
exhaustive with its two arms (a missing arm is a build error, CS8509) and a pattern applies to the
contained value. Exceptions are for bugs, not for control flow.

```csharp
// Propagate, with a value: the pattern binds it, and the error is returned when there is none
var result = await git.GetStatusAsync(wd);
if (result is not Status status) return result.Error;

// Propagate, no value
if (await git.FetchValueAsync(key, wd) is Error e) return e;

// Branch on the outcome: exhaustive, no discard arm
return await server.PullAsync(name, wd) switch
{
    Success => Result.Ok,
    Error e => new Error("Failed to pull", e),
};

// A fallback instead of an error
var tags = await git.GetTagsAsync(wd) is IReadOnlyList<Tag> t ? t : [];

// Create and wrap errors; the constructor records the caller's file and line as Origin
return new Error($"Folder missing: {path}");
return new Error("Failed to merge", inner: e);

// A throwing API, e.g. a file call, becomes a result at the boundary
if (Result.Catch(() => File.Move(src, dst)) is Error e) return e;

// Returning: implicit conversions mean you just return the value or the error
return commits;                       // → Result<IReadOnlyList<Commit>>
return Result.Ok;                     // → Result
```

Things to know:

- `result.Error` is the one accessor that trusts the caller: it throws a `ResultException` on a
  value, so use it only right after a pattern ruled the value out, as above. That exception is
  what every misuse of a result throws, and `Result.Catch` lets it through, since it is a bug and
  not a failure of the API being guarded. A pattern variable declared in an `if` condition is
  scoped to the enclosing block, so a method with several guards names its errors (`pushError`,
  `deleteError`) rather than reusing `e`.
- **Name the exact type in the pattern.** `Commit`, `Status`, `ConflictFile` and friends exist in
  both `gmd.Git` and `gmd.Server`, and a pattern naming the wrong twin compiles and never matches.
  Spell the type as the file already does (`Git.Commit`, `Server.Repo`, the `GitStatus` alias).
- `Value` is the compiler's window into the union, not an accessor: every pattern on a result is
  lowered to a pattern on it, so it returns the `Error` too and never throws. Match on the result
  rather than read it. The one exception is generic code, where `result is T value` is refused
  (CS8780: with a type parameter the compiler cannot tell the struct from its contents), so match
  `result.Value is T value` there. The spec's optional `HasValue` / `TryGetValue` members are left
  out, since they only pay off for a union that keeps value types unboxed.
- An `Error` wraps at most one thing, another `Error` or an exception, so `AllMessages()` is this
  message followed by the wrapped one's messages, outermost first.
- A tuple cannot be bound by a union pattern that declares a variable, so a result carries a small
  record instead (`CloneInfo`, `UpdateAvailability`, `BlameHeader`).
- `ICmd` returns `Result<string>`; a failed command is a `CmdError` with the exit code and both outputs,
  matched as `result is CmdError e && e.Output.Contains("CONFLICT")`. Its `Origin` is the method that
  ran the command, passed down through `ICmd` as caller info. `RunRawAsync` is for the few commands
  whose non-zero exit is an answer rather than a failure.
- A command that does not run for a reason that is no failure (nothing to push, changes to commit
  first) returns a `Notice` (`Cui/Common/StatusLine.cs`), an `Error` the command runner shows on
  the status line at the bottom of the log view rather than in an error box. What a command did is
  said there too, with `IStatusLine.Info`; a key that cannot act says why rather than doing nothing.
  What a command is doing while git works is said with `using (status.Progress("Pushing 'main'"))`
  around the git call, shown until it ends, when what it did replaces it or the hints come back.
- A git command that stops on conflicts returns a `ConflictError` (`Git/ConflictError.cs`, made
  with `ConflictError.ToConflict`). The command runner finds it however deeply it is wrapped,
  refreshes, and shows `RepoCommands.ShowConflicts`, the files and the way on, not the error.
- There is no conversion to `bool`, so `Result<bool>` is a value like any other. `default(Result<T>)` holds
  nothing and matches neither arm, and converting one to `Result` throws rather than passing it off
  as a success.
- The attribute the compiler recognizes the union by, `UnionAttribute`, is .NET 11's own, the
  target framework, built with the SDK pinned in `global.json` (docs/UPGRADING.md has how to move
  to the next .NET).

### Formatting: CSharpier owns it

**Never hand-format C#, and never argue with the formatter.** [CSharpier](https://csharpier.com)
is the single source of truth for layout (line breaks, spacing, wrapping, `using` order), and
it also formats `.csproj` files. Settings are in `.csharpierrc` (`printWidth` is **120** — the
default 100 would explode this codebase's one-line delegation methods into one parameter per
line); `.csharpierignore` and `.gitignore` are both honored, so `obj/`/`bin/` are skipped.
`endOfLine` is `lf`, and `.gitattributes` checks out LF on every platform, because a raw string
literal keeps the line endings of its source file: with a CRLF checkout every multi-line expected
value in the tests becomes `\r\n`, and some 80 of them fail on Windows. A Debug build repairs such
a tree, since the format pass rewrites the endings before compiling.

It runs in three places: on save in VS Code (`editor.formatOnSave` + the `csharpier-vscode`
extension), on build (the `CSharpier.MsBuild` package in every `.csproj`, which formats the whole
project folder, and every `.cs` file is in one), and in CI. There is deliberately no pre-commit
hook: the one there was started CSharpier once per staged file, so a merge commit, which stages
every file the branch changed, took half a minute or more, and the three above already cover it —
`scripts/test` before every commit is a Debug build. The MSBuild integration behaves differently
per configuration, which matters:

- **Debug** — *formats* the sources in place before compiling. A `dotnet build` can therefore
  modify files in the working tree. This is intended.
- **Release** — *checks* only, and **fails the build** if anything is unformatted. This is why
  CI runs an explicit `csharpier check` step *before* `scripts/build`: `scripts/build` runs
  `dotnet test` (Debug) first, which would silently format everything and hide the problem from the
  Release check.
- Escape hatch: `dotnet build -p:CSharpier_Bypass=true`.

CSharpier is a local dotnet tool pinned in `.config/dotnet-tools.json`; run `dotnet tool restore`
if `dotnet csharpier` is not found, then `dotnet csharpier format .` / `check .`.
`.editorconfig` deliberately contains **no** whitespace or wrapping rules — only naming rules
and non-layout code style, so it cannot conflict with CSharpier. C# raw string literals
(`$"""…"""`) are indentation-normalized against their closing delimiter, so re-indenting one does
not change the string's value.

### Style as found in this codebase

- Namespaces are file-scoped (`namespace gmd.Git.Private;`), one type family per file, and
  `interface IFoo` usually sits directly above `class Foo` in the same file.
- Fields are `readonly` and *not* prefixed (`readonly IGit git;`), assigned in a plain
  constructor — no primary constructors.
- **Collection expressions (`[]`) are preferred for new and touched code** — `List<string> x = [];`
  and `return [];` rather than `new List<string>()` / `new string[0]`. Most of the codebase
  predates C# 12 and still uses the old form; it is being migrated gradually rather than in one
  sweep, so expect both styles to coexist. The relevant analyzers (IDE0028, IDE0300–IDE0305) are
  enabled as suggestions in `.editorconfig`, so the IDE will point out remaining sites as you work.
- Expression-bodied one-line members are used heavily for delegation (see `Git.cs`).
- Nullable reference types and implicit usings are **on**; `gmd/Usings.cs` holds the global
  usings and `[assembly: InternalsVisibleTo("gmdTest")]` (so tests can reach `internal` types, and
  the same for `gmdE2eTest`).
- Every git-facing method takes a trailing `string wd` — the repo working directory. It is
  threaded through explicitly rather than stored; keep doing that.
- Async methods end in `Async` and return `Task<Result<...>>`. `RunInBackground()`
  (`Utils/TaskExtensions.cs`) is the fire-and-forget helper; on a `Task<Result>` or
  `Task<Result<T>>` it logs an error result as a warning, so a task whose failure is expected
  handles its own result instead, as the background fetch in `RepoView` does.
- Comments explain *why* / describe the algorithm step. The `Augmented` and graph code relies
  on them — keep them accurate rather than deleting them.

### UI threading

Terminal.Gui has a single main loop thread. Marshal back with `UI.Post(...)`
(`Cui/Common/UI.cs`), assert with `UI.AssertOnUIThread()` / `Threading.AssertIsMainThread()`.
`UI.Post` and every await on the main loop go through `MainLoopQueue`, gmd's own synchronization
context, run as each iteration of the main loop starts, a dialog's too: Terminal.Gui 2.5's own runs
posted work as a timer, holding the lock of the timers meanwhile, so a dialog opened after an await
made every thread that posted wait until it closed. Post always queues; 2.x's `Invoke` runs the
action at once on the main loop. 2.x sleeps between iterations, up to 40 ms at its 25 a second, and
cannot be woken, so each await on the main loop resumes that much later: nothing for a command's few,
but a loop of awaits that never touches the UI awaits with `ConfigureAwait(false)`, or it crawls (the
updater's download, a read per 16 KB, took five minutes for 130 MB). And 2.x marks every view drawn once a draw is done, so a view that
changes another while it is drawn (a label it fills in, the key-hint line it is followed by) posts
that change, or it is never drawn. So does a change of the focus made as the focus changes
(`HasFocusChanged`): 2.x throws when the view it was moving the focus to has not got it, and gmd
crashes. The arrow keys move the focus too, in 2.x, wherever the view with it has no use for them.
A paste from the terminal (bracketed paste) is gmd's to place: `UI.Paste` puts it into the input the
keys go to (`IPasteTarget`), since 2.x gives it to the view it last recorded as focused, which in a
dialog just opened is the inside of its frame, and drops it where no input has the keys.

The colors are names (`ColorName`, `Cui/Common/Drawing/Color.cs`), drawn in the RGB of the `Palette` in use:
dark (Campbell) or light, picked by the terminal's own background, which 2.x asks the terminal for,
or the 16 colors of the terminal's theme on black, as gmd looked with 1.x, for a terminal of 16
colors and the setting `Colors` ("auto", "dark", "light", "16"). The views Terminal.Gui draws, e.g.
the text inputs, read gmd's colors through `WithScheme`, as they are when drawn.
Dialogs run via `UI.RunDialog`; message boxes via `UI.InfoMessage` / `UI.ErrorMessage`.
A broken invariant is `throw Asserter.Fail(...)` (or `Asserter.Requires(...)`), reported to
`ExceptionHandling` before it is thrown, which logs it and stops the main loop, so a catch that takes
it for a failure cannot hide it; `Result.Catch` and `IsNotFatal` let it through. So does every other
bug, an exception no one caught on the main loop, in a `RunInBackground` task or on a thread of its
own, and `Program` says what failed once the terminal is given back.

### Persistence

- `~/.gmdconfig` — user config (`Common/Config.cs` + `ConfigService`), JSON via `FileStore`, which
  several gmd instances share: a write reads the file afresh and renames a new file over it, and a
  file that is not json is set aside as `<file>.unreadable` rather than stopping gmd.
- Per-repo state — `Common/RepoConfig.cs`.
- Branch metadata — `.git/gmd-metadata.json`, via `MetaDataService`, shared through origin only when
  the shared branch structure is on.

## Testing

MSTest 4.x + coverlet in `gmdTest/`, mirroring the `gmd/` folder layout — put a test at the path
mirroring its subject, e.g. `gmdTest/Server/Private/Augmented/Private/AugmenterTest.cs`. Tests that
need a real repository use `TempRepo`; **never** run git against this working tree. Growing this
suite is an explicit goal — see the open issues in `.notes/MODERNIZATION.md`.

The one exception to that layout is the end-to-end tier, which is a project of its own,
`gmdE2eTest/`, so that it can run in parallel (see `TmuxSession` below). It compiles the fixtures it
shares with `gmdTest` (`TempRepo`, `TempHome`, `Proc`, `ResultAssert`) as linked files rather than
copies, so they stay in `gmdTest/Fixtures/`. `scripts/test` runs both projects. Inside it the same
rule holds: one class per area of the app, placed as the code it reaches is in `gmd/Cui/` —
`Cui/Diff/DiffViewTest.cs`, `Cui/RepoView/BranchTest.cs`, `Cui/Worktrees/WorktreeTest.cs` and so on. The
`Integration` and `E2e` categories are set once for the whole assembly in its `TestSetup.cs`, so a new
class needs nothing but `[TestClass]` to be kept out of the fast run.

There are five pieces of test infrastructure; use them rather than inventing a sixth way.

**`RepoBuilder`** (`gmdTest/Fixtures/`) builds a `GitRepo` — the raw facts git would report —
and runs the real augmentation pipeline. Commits are declared **newest first** (git log order)
and named with short hex-ish names that expand to full 40-character ids:

```csharp
var repo = await new RepoBuilder()
    .Commit("c3", "Merge branch 'dev' into main", "c2", "d1")   // parents last
    .Commit("d1", "Feature work", "c1")
    .Commit("c2", "Second", "c1")
    .Commit("c1", "Initial")
    .BranchWithRemote("main", "c3", isCurrent: true)            // adds main + origin/main
    .LocalBranch("dev", "d1")
    .AugmentAsync();

Assert.AreEqual("dev", repo.CommitsById[RepoBuilder.Sha("d1")].Branch!.Name);
```

Watch out: a commit declared with no parents is a **root**, so forgetting the parent silently
changes the graph under test rather than failing loudly.

`AugmentAsync()` stops at the `WorkRepo`. `ViewRepoAsync(...)` goes all the way to the
`Server.Repo` the UI renders — augmentation, the uncommitted commit, and the branches the user
chose to show — by building the real `AugmentedService` and `ViewRepoCreator` with the fakes in
`gmdTest/Fixtures/` (`FakeGit`, `FakeFileMonitor`, `FakeMetaDataService`, `FakeRepoConfig`).
`FakeGit` implements only the members the pipeline reaches and throws on the rest, so a test that
starts depending on git fails loudly. `builder.Config` is the in-memory `IRepoConfigService`, for
tests that set branch colors or branch order. (`FakeMainThread` is separate — it stands in for `UI` in
`FileMonitorTest`, which drives the timer tick by hand.)

**`GraphText`** (`gmdTest/Fixtures/`) draws the graph of a view repo as plain text, so the
expected value is a picture that can be reviewed by looking at it:

```csharp
var repo = await new RepoBuilder()
    .Commit("c2", "Second", "c1")
    .Commit("c1", "Initial")
    .BranchWithRemote("main", "c2", isCurrent: true)
    .ViewRepoAsync();                         // or ViewRepoAsync("dev"), ViewRepoAsync(ShowBranches.AllActive)

Assert.AreEqual(
    """
    ┣─┺  Second
    ┗    Initial
    """,
    GraphText.WithSubjects(repo));
```

`Of` is the graph alone, `WithSubjects` adds the commit subject, and `ColorsOf` gives one letter
per rune telling its color (`M` magenta, `B` blue, `W` white, …), aligned under `Of`. Use raw
string literals for the expected value — they keep the picture readable and their value is
unaffected by CSharpier re-indenting them. `DiffText` does the same for the rows of a diff, and
both take their color letters from `TextColors`.

The other fakes in `gmdTest/Fixtures/`: `FakeRepoSnapshot` stands in for `IRepoSnapshot`, for the log
view's writer and menus, and `FakeRepoView` for the view, which `FakeRepoView.Context` puts in a
`CommandContext` for the command classes and menus; `FakeSpellChecker` has the word list a test gives it; `FakeConfigService`
is a config whose `Set` sticks, for a test of what a class saves rather than reads; `FakeMetaDataFile`
is the metadata's file in the git dir, for the tests of `MetaDataService`.

**`FakeCmd`** (`gmdTest/Utils/`) is a double for `ICmd`, the seam between the git services and
the `git` executable. Every git service takes `ICmd` in its constructor, so canned output tests
all parsing with no subprocess:

```csharp
var cmd = new FakeCmd(gitLogOutput);            // or FakeCmd.Fail("fatal: ...")
var log = new LogService(cmd);
var commits = AssertOk(await log.GetLogAsync(100, "/wd"));
StringAssert.Contains(cmd.Calls[0].Args, "--max-count=100");
```

**`TempRepo`** (`gmdTest/Fixtures/`) is the opposite end: a throwaway repository in the system
temp folder, driven through the real `git` executable and the real `IGit` services. It is the
canary for git version and output-format drift, which canned output cannot catch, so keep these
few and small — `FakeCmd` is the right tool for anything about parsing:

```csharp
using var repo = await TempRepo.CreateAsync();      // 'main', local config set, no commits yet
var c1 = await repo.CommitFileAsync("file.txt", "text\n", "Initial");
AssertOk(await repo.Git.CreateBranchAsync("dev", true, repo.Path));
await repo.AddOriginAsync();                        // a bare repo next door, for push/fetch
await repo.GitAsync("reset --hard HEAD~1");         // raw git, for what IGit has no method for
```

The repository is deleted on `Dispose`, and nothing outside its temp folder is ever touched —
`Dispose` refuses to delete a path it did not create. `GitIntegrationTest`,
`AugmentedServiceIntegrationTest` and the process tests in `CmdTest` carry
`[TestCategory("Integration")]`, which is what the fast filter in Commands excludes; so do
`InferenceDumpTest` and `RefreshTimingTest`, which are inconclusive unless their variables name a
repository.

`CommitFileAtAsync` / `CommitAtAsync` / `GitAt` pin the author *and* committer dates. Use them for
any fixture whose drawn output is asserted: they fix the time column, make the commit ids
reproducible (a commit object is just its tree, parents, identity, dates and message), and — the
part that is not cosmetic — remove the row-order flake, since `git log --all --date-order` orders by
commit date and has nothing to break a tie with. They go around `IGit` because no `IGit` method takes
environment variables, and `GIT_COMMITTER_DATE` is the only way to set a committer date.

**`TmuxSession`** (`gmdE2eTest/Fixtures/`) is the end-to-end tier: the built binary, real git, a real
pty. tmux keeps a screen model, so `capture-pane` gives back the rendered screen, and that is what
is asserted — the drawing, the layout, the key dispatch and the dialogs, none of which anything
else in the suite reaches. It names no Terminal.Gui type, deliberately, so it is as valid against a
2.x build as a 1.x one, and it was the acceptance suite of the port to 2.x. `ScreenText` normalizes a capture, `TempHome` isolates the home directory
and `E2eRepo` builds the fixture repo:

```csharp
using var repo = await E2eRepo.CreateAsync();
using var gmd = TmuxSession.StartGmd(repo);            // 120x40, hermetic env, updater off
ScreenText.AssertEqual("""<a picture of the screen>""", gmd.WaitFor("Initial"), repo.Path);
gmd.Send("Enter");                                     // a key; SendText types into a dialog
gmd.WaitUntilGone("Gmd Help Guide");                   // i.e. "the dialog closed"
```

The start page's tests lay out the home first, `TempHome.SetRecentFolders` and
`StartGmd(home, folder)`, with the repos it lists as `.git` folders in it, so they read `~/...` on
every machine.

Colors are assertable too: `gmd.CaptureColors()` keeps them as ANSI, and `ScreenText.ColorsOf` /
`ColorRows` / `BackgroundRows` turn that into one letter per cell lined up under the text, exactly
as `GraphText.ColorsOf` does for the graph column — uppercase for a normal color, lowercase for its
bright variant (`M` magenta, `m` bright magenta, `W` white, `D` dark, `.` black), which are the 16
colors `TempHome` has gmd draw in (`"Colors": "16"`): the RGB of gmd's own palettes has no letters.
The color carries on from row to row, as tmux writes it. `BackgroundRows`
is how the current row's highlight is reached, that being a background rather than a foreground.
So is the cursor: `gmd.IsCursorVisible` and `gmd.CursorPosition` come from tmux's pane state, which
is how "the caret is back in the text field after the menu closed" is asserted.

Run them with `scripts/test --filter "TestCategory=E2e"`; they also carry `Integration`, so the fast
filter above excludes them. They run **in parallel**, eight at a time (`[assembly: Parallelize]` in
`gmdE2eTest/TestSetup.cs`), which took the tier from about four minutes to about thirty seconds —
a test is nearly all waiting for a screen to settle, not CPU. It has since grown, so a run is bound
by the total spread over eight workers again rather than by its longest test, the thirty second
worktree re-read. `-- MSTest.Parallelize.Workers=1` after the
other arguments runs them one at a time again. Nine things they do that matter, and that a new
test must keep doing:

- **A throwaway `$HOME` per session**, seeded with `CheckUpdates: false` — see the `HOME` paragraph
  under "Running the TUI from a non-interactive shell" for why both halves are mandatory. It also
  seeds `ShowKeyHints: false`: the key-hint line is the bottom row, so with it on every snapshot of a
  whole screen would carry thirty blank rows and the hints. `StartGmd(..., isKeyHints: true)` turns
  it on, for the tests about it (`KeyHintTest`) and for the demo, which shows gmd as a user has it.
- **An empty `DISPLAY`, `WAYLAND_DISPLAY` and `WSL_DISTRO_NAME`**, so gmd finds no clipboard tool it
  can reach and copies through the terminal instead (OSC 52). `set-clipboard on` then makes tmux
  keep the sequence as a buffer, which `gmd.Clipboard()` reads back — the only way to assert a copy
  — and a copy on a developer's desktop no longer overwrites their real clipboard. **An empty
  `BROWSER`** too, so that opening a page never reaches the developer's browser; gmd copies the
  link instead, which is asserted the same way.
- **`TZ=UTC` and `LC_ALL=C.UTF-8`**, since the time column is local time formatted with the current
  culture, and the UI is drawn with `● ┣ ┅ Ϙ`.
- **A private tmux server** (`-L <socket> -f <conf>`, socket inside the temp home) so the
  developer's `~/.tmux.conf` and running server cannot change a capture or be disturbed by one.
- **gmd says when it is idle (`GMD_E2E=1`).** Started by the tests, gmd writes its state as the
  terminal's title, `gmd-e2e idle 12 1` (`Cui/Common/E2eProbe.cs`): idle or busy (git working with
  keys dropped, posted work, a view to draw, the background reads marked `UI.Busy()`), the keys it had
  and how many it dropped. `TmuxSession` reads it as `#{pane_title}`: a wait takes a screen only
  while gmd is idle, and `Send` waits for gmd to take its keys and sends again those it dropped, which
  it never acted on. The title is written after a frame on the same output, so the frame of a change of
  title is whole by the time tmux shows it. Mark new background work that changes the screen with `UI.Busy()`.
- **Polling, never sleeping.** `WaitFor` waits for the text *and* for three identical captures in a
  row, while gmd says it is idle. The stability half is not optional: gmd **drops** keystrokes while
  a git command is running (`Progress.Show` → `UI.StopInput` → `KeyGate`), before the marquee shows
  that it does, so a key sent into a moving screen is lost, not queued; `Send` sends again what gmd
  says it dropped, but a key meant for one screen can still land on the next. And before asserting what a key changed, wait for the change
  itself (`WaitFor` its text, `WaitUntil` for a color), not for a stable screen: one unchanged for
  three polls is also the screen from before a key that a loaded machine, as CI is, has not acted on
  yet. Three tests flaked in CI that way.
- **A fresh repo per test.** `<repo>/.git/.gmdconfig` holds the shown-branch list and is rewritten
  on every repo show, and it is the one piece of state `HOME` cannot isolate.
- **Pinned dates when the test lets gmd commit.** `StartGmd(repo, commitTime: …)` puts
  `GIT_AUTHOR_DATE`/`GIT_COMMITTER_DATE` into gmd's environment, which the `git` it shells out to
  inherits, so the commit it makes has a fixed sha and time and is asserted rather than masked —
  what `CommitFileAtAsync` does for fixture commits. Opt in per test: it pins every commit of that
  session to one second, and two of those have nothing to order them by. `E2eRepo` has
  `CreateWithChangesAsync` for a working tree with something to commit; the uncommitted row's own
  time is `DateTime.Now`, so that one row goes through `ScreenText.MaskTimes`.
- **Nothing shared with the other tests**, since several run at once: everything a test touches is
  its own repo, HOME and tmux server, and it changes nothing process-wide — no culture, environment
  variable or current directory. Waiting blocks a thread pool thread for the whole test, which is
  why `TestSetup` raises the pool's minimum; without that, six workers on two cores starved the pool
  and a run took ten minutes.

Seven traps worth knowing before adding one:

- **`Escape` in the log view asks "Quit gmd?", with Yes as the default** — never send a "safety"
  Escape: it leaves the question up, and the next `Enter` quits.
- A modal dialog is drawn *over* the log view rather than replacing it, so the rows behind it still
  match whatever `WaitFor` is looking for. Use `WaitUntilGone` to mean "closed".
- **A status message is drawn over the bottom row for five seconds** after a commit, a push, a pull,
  or a key that could not act, and while git works on one of the first three. With the key hints
  off, a whole-screen snapshot taken then has thirty blank rows and the message in it. Compare the
  log with `ScreenText.Rows` and the message with `ScreenText.LastLine`, as `PushPullTest` does.
- For the keys that act on the hoovered branch (`s`, `e`, `b`, `m`, `h`, `g`, and `p` / `u`, which
  act on the current branch when nothing is hoovered), **the application bar does not tell you what
  the hoover is on** (the key-hint line does, by name, but it is off in these tests) — with the
  hints off, its `commit on main` at the right names the current row's commit and its branch, never
  the hoover. Press `m` and read the `Branch: <name>` menu title; that is the only readout from
  outside. And expect the hoover to stay
  where it was after a command rather than follow what appeared: after `Enter` opens a branch it is
  still on the branch it was on, which is why `s` straight after looks like a dropped keystroke.
- **A letter sent to an open menu picks the item showing it** (`MenuShortcuts`), as Enter would.
  Drive a menu by the arrows and Enter, or by the letter on purpose, never by typing into it.
- **One key per `Send` when driving a menu**, with a `WaitForStable` after each. `Send("Down",
  "Down", …)` in one call loses keys — a menu redraw drops whatever was sent behind it, so five
  arrived as three, and a miscounted menu runs the wrong command. Same "never send a key into a
  screen that has not settled" rule, and it applies even though no git command is running. It is not
  only menus: in the log view, ten `Down`s sent in one call moved the cursor five rows.
- **Walk a menu to an item by its name, `gmd.SelectMenuItem("Undo")`, not by a count of moves.**
  `OnCursorDown` skips disabled items, so the same item is a different number of moves in a repo
  with a remote than in one without, and a count breaks whenever an item above it is added or
  moved. `SelectMenuItem` sends one `Down` at a time, waits for each to move the cursor, and stops
  on the item drawn highlighted, in any palette. Wait for the menu first (`WaitFor` an item of it).

When a snapshot disagrees, `AssertEqual` prints the actual screen ready to paste back in, and
`GMD_E2E_KEEP=1` leaves the session up to attach to.

The same machinery records the README's animation, `gmd/doc/Animation.gif`, which `scripts/demo`
re-records. `gmdE2eTest/Demo/DemoTest.cs` is the script: an end-to-end test in all but asserting,
run only when `scripts/demo` names a cast file for it (skipped otherwise), on `DemoRepo`, a
repository made to look like a team's. `DemoRecording` turns the settled screens into an asciicast,
each shown for as long as the script says rather than as long as it took, with a caption panel under
them that says what the frames show, its keys written between backticks drawn as key caps, and each
caption a scene numbered of how many (`9/18`), and `scripts/demo` renders that with agg, which
`scripts/installagg` installs with its fonts (`scripts/installtools` and `scripts/cloud-setup` run
it). Everything is pinned, including what would differ
between runs on screen (the temp path, the uncommitted row's `DateTime.Now`), so two recordings are
byte for byte the same and the GIF only changes when what gmd draws does. It is drawn in the dark
palette (`TempHome.Create(colors: "dark")`), as a user sees gmd, not in the 16 colors the other
end-to-end tests draw in, which have none of the branch and code colors. When gmd's UI changes in
a way the demo passes through, re-record it; when a step of the script goes wrong, `CAST=<path>
scripts/demo` keeps the cast, and `agg --select marker:<label>` renders the frame of one step. The
same run makes the two pictures the README compares, `GitLog.gif`, git's own `log --graph` of the
demo's repository, and `GmdLog.gif`, gmd's log of it (`RecordReadmePictures`), so re-record when the
log view changes too.

Other things to know:

- `gmdTest/Usings.cs` provides the global usings (`Assert`, `Log`, and `AssertOk` / `AssertError`
  from `gmdTest/Fixtures/ResultAssert.cs`, which return the value or the `Error` they assert), and
  `internal` types are visible to tests, so services can be constructed directly
  (`new BranchNameService()`) — no DI.
- **The test process runs under a throwaway `$HOME`**, set by `gmdTest/TestSetup.cs`
  (`[AssemblyInitialize]`) before anything can log — otherwise `scripts/test` buries the
  developer's `~/gmd.log` under its lines and rotates it away, since any test running a git command
  goes through `Cmd`, which logs. `~/gmd.log` during a run is at `/tmp/gmdTest-home-*/gmd.log`.
  `gmdE2eTest/TestSetup.cs` does the same for its own process, since each test assembly runs its own
  `[AssemblyInitialize]`.
- The whole inference chain is constructible by hand and touches no git, disk or terminal:
  `Augmenter` → `BranchStructureService` → its three stage services → `BranchNameService`.
  `RepoBuilder.NewAugmenter()` wires the lot up, so use that rather than repeating it.
- Anything that *draws* needs a driver; constructing and driving a view does not. `ContentViewTest`
  builds a real `ContentView`, sets its `Frame` (which is where its height comes from) and exercises
  everything on it except drawing. Keep logic out of the view classes so it stays reachable this way
  — that is why `ContentScroll`, `ContentSelection`, `Hoover`, `ShownHistory`, `SearchMatches`, `RowSearch`, `DiffLines`, `LeftOutLines`,
  `HiddenNews`, `CurrentBranchShown`, `KeyHints`, `DiffSyntax`, `BlameSyntax`, `ConflictSyntax`, `CodeLines`, `CodeScopes`, `BranchFinder`, `FileTree`, `FileFinder`, `FileBrowseRows`, `FolderTree`, `FolderFinder`, `FolderBrowseRows`, `BranchUndo`, `ForcePushes`, `RewrittenHere`,
  `MenuDimensions`, `MenuRows`, `MenuShortcuts`, `ChoiceRow`, `KeyGate`, `KeyHintLine`, `LogKeys`, `TextContextMenu`, `SpellSpans`, `SpellHint`,
  `WorktreeRows`, `LostWorkRows`, `DeletedBranchRows`, `MergedBranchRows`, `TagRows`, `StartRows`, `LoginQuestion`, `BlameColumns`, `CommitFiles`, `CommitRewrite`, `CommitCopy`, `LineWords`, `DiffFileList`, `SideChanges`, `ConflictCombine`, `ConflictFileList`, `ConflictTyping`, `ConflictDecisions` and `ConflictResolution` exist. `Text.ToString()`
  flattens styled output to a plain string, which is how `GraphText` snapshots `GraphWriter` output
  with no driver at all.
- Terminal.Gui 2.x can be driven headlessly, with input injection and a test driver, so drawing *is*
  testable without a terminal — not adopted by the suite yet; see the headless-drawing note in
  `.notes/MODERNIZATION.md` first.
- `gmdTest` runs sequentially (no `.runsettings`), and has to: run in parallel, 4 of 15 runs failed.
  `LogServiceTest` and `TimeDateExtensionsTest` change `CultureInfo.DefaultThreadCurrentCulture`, and
  `GitIntegrationTest` sets `GIT_EDITOR`. MSTest sets parallelism per assembly (`[Parallelize]` has no
  class form), which is why the end-to-end tests, which can run in parallel, are a project of their own.

Always run `scripts/test` before reporting work done. Prefer adding a regression test with every
bug fix — that is the agreed direction for this repo. When the subject is a parser or the
inference pipeline, write the failing test first; both have already hidden real bugs.

For the inference pipeline the tests are **characterization** tests: they pin down what the code
actually does, not what it ought to do. Do not guess the expected values — discover them, then
assert. The quickest way is a throwaway test that dumps the result and fails
(`Assert.Fail(dumpOfEveryCommitAndBranch)`), read the real output, write the assertions, delete the
probe. Guessing produces tests that encode a bug as correct, or that fail for the wrong reason.
`Console.WriteLine` in a test is swallowed by the default logger, hence dumping via the failure
message.

## Gotchas

- **Nothing is published by a push.** A preview (from `dev`) or a release (from `main`) is made only
  by running the Release workflow, `.github/workflows/release.yml`, by hand or with the `release`
  skill; every push only tests (`build.yml`). docs/RELEASING.md is the process.
- **`CHANGELOG.md` is written by hand, for users** (or by Claude, the `release` skill), never
  generated. The notes of the next release are its `## [Unreleased]` section on `dev`, grouped
  New, Improved, Changed and Fixed (the style is in docs/RELEASING.md); a release stamps that
  heading with its version (`scripts/changelog`), and a release with no notes is refused.
- **`gmd/Build.cs` contains CI placeholders.** The literals `"BUILD_TIME"` and `"BUILD_SHA"`
  are `sed`-replaced by `.github/workflows/release.yml`. Do not rename, reformat or
  move that file or those strings.
- **Version lives in `gmd/Build.cs`** (`MajorVersion`/`MinorVersion`); the last two version
  components are derived from build time there. `dev` holds the major.minor of the next
  release, which its previews carry too. A release makes its version commit on `dev` (`Release
  v<version>`, the change log heading), merges `dev` into `main` with `--no-ff`, and then raises
  `MinorVersion` on `dev` (`Start v<major>.<minor>`), all pushed only once the tests pass; so `main`
  is never merged back into `dev`, and `main` moves only by the workflow. A release not above the
  latest one in major.minor is refused; a new major is set by hand on `dev`. The latest release is
  GitHub's, read with `gh`, since a version tag in git can be a preview's.
- **A Debug build rewrites source files** (CSharpier formatting — see above). Do not be
  surprised by a dirty working tree after `dotnet build`.
- **No git process gmd starts can open an editor.** `Cmd.NeverOpenAnEditor` forces `GIT_EDITOR`
  and `GIT_SEQUENCE_EDITOR` on every process started through `Cmd.Command`, which is every git
  call, because a `rebase --continue` opening the user's editor would hang gmd behind the terminal
  it owns. It is done there and not per command line because `GIT_EDITOR` beats
  `-c core.editor=…`, so a flag is silently ineffective for any user who has that set.
- **No git process gmd starts takes a lock it can do without.** `Cmd.NeverTakeOptionalLocks` sets
  `GIT_OPTIONAL_LOCKS=0`: the status gmd reads in the background, after the file monitor sees a
  change, otherwise rewrote the index under `index.lock`, and a `rebase --continue` the user ran at
  that moment failed on the lock.
- **No git process gmd starts can ask on the terminal either.** `Cmd.NeverAskOnTheTerminal` sets
  `GIT_TERMINAL_PROMPT=0` and `SSH_ASKPASS_REQUIRE=force` with gmd itself as `SSH_ASKPASS`, and
  stdin is a pipe closed at once: a passphrase prompt drawn over the UI took the keys typed for gmd.
  gmd started as the askpass (`GMD_ASKPASS=1`, checked first thing in `Main`) asks the gmd that ran
  the git, over a named pipe with a token (`Askpass`, `AskpassServer`), which shows `LoginDlg` and
  sends the answer back. A command run in the background must not raise a dialog by itself: start
  it inside `using (Askpass.NeverAsk())` (an AsyncLocal, so it reaches `Cmd` through the awaits),
  as the background fetch and the metadata sync are. What failed is said on stderr, where
  `LoginError` finds it; wrap every remote command's result in `LoginError.ToLogin`, and show
  remote errors with `LoginAdvice.Text`: `LoginError` says what failed, `LoginAdvice` what to do
  about it, in gmd's words. docs/CONTRIBUTING.md has how to try the dialog by hand.
- **Git's output is parsed as gmd asks for it, not as the user's config makes it.** Config changes
  porcelain output in a pipe too (`diff.noprefix`, `color.ui=always`, `log.showSignature`, …), so a
  command whose output is parsed pins its format, as `DiffService.DiffFormat` and
  `LogService.CommitFormat` do. A path in the output is read with `-z` where git offers it, and
  unquoted (`QuotedPath`) where not, since git writes `ä` as `"\303\244"`. `Cmd` reads output whole,
  a `\r\n` as a `\n` and a lone `\r` kept, but a diff with its `\r\n` (`isKeepCr`), so that the diff
  view can show a change of line ends; a parser of content lines expects a `\r` in them. A message or a path given
  to git goes through `Cmd.Quote`, never into plain quotes, which a `\"` in it breaks out of.
- **`.git` is not always a folder.** In a linked worktree it is a file pointing at the git dir, so
  resolve it rather than join `.git` onto a path: `GitDir.Resolve` (`Git/GitDir.cs`) gives the
  `GitDirPath` (HEAD, the index, a stopped merge) and the `CommonDirPath` (refs, config,
  `.gmdconfig`, shared by all worktrees).
- **Git speaks English to gmd.** `Cmd.InEnglish` sets `LANGUAGE=en` on the same processes, since
  gmd recognizes outcomes by git's messages (`CONFLICT`, `would be overwritten by checkout`, …),
  and a translated git turned each of those into a plain error box. Match on git's English text.
- **`gmdSetup.exe` is a prebuilt binary committed to the repo**
  (`gmd/Installation/installer/`). Neither `scripts/build` nor CI builds the Inno Setup installer;
  CI just uploads the committed file. Rebuilding it requires Windows + `BuildSetup.bat`.
- **The `gmd_linux` and `gmd_windows` release assets are duplicates** of `gmd_linux_x64` and
  `gmd.exe`, kept under the original names because the built-in updater falls back to the first and
  updates Windows from the second (`ReleaseChoice.BinaryNames`), as the committed installer does
  (`Setup/gmd.iss`). Do not drop them from the release workflow. `gmd.exe` is the one the README
  offers, since it runs as it is named. The release notes on GitHub are the `Unreleased` section of
  `CHANGELOG.md` (`Write release notes`), under a line saying it is a preview for a preview.
  Only the latest five previews are kept (`Prune old previews`), with their tags, except a tag on
  main's first-parent line, where some older previews are.
- **The Homebrew tap, `michael-reichenauer/homebrew-tap`, is written by the release workflow**
  for every release from `main` (`scripts/brewformula`, pushed with the deploy key in the secret
  `HOMEBREW_TAP_KEY`; docs/CONTRIBUTING.md has the setup). Its formula names the release assets
  too, and gmd knows a brewed binary by the formula's name in its path, so keep the formula `gmd`.
- **`devcontainer-feature/` is the dev container feature `gmd`**, tested on every change and
  published from `main` by `.github/workflows/devcontainer-feature.yml`, at the version in its
  `devcontainer-feature.json`: bump that version, or the change is not published.
- **The updater of one version installs the next**, so a bug in `gmd/Installation/` ships unseen
  and shows one release later, at users who can then only reinstall by hand. Whatever the gmd
  versions out there rely on stays: the asset names and `SHA256SUMS`, the `v<a.b.c.d>` tags, the
  `<binary>.tmp_` files `CleanUp` deletes for them, and the askpass channel, since a gmd left
  running after an update runs the new binary as its askpass. `BinaryInstaller` checks the new
  binary before the swap (its checksum, and that it runs and says its version); keep both checks.
  Its tests run the Windows swap too, but not on Windows, where only renaming the running exe is
  allowed: try an updater change through two dev previews, with a real update on Linux, macOS and
  Windows, before it goes to `main`.
- Branch layout: `main` = releases, `dev` = pre-releases, each published only by the Release
  workflow. Work on feature branches and target `dev` unless told otherwise.
- `Utils/GlobPatterns/` is vendored third-party-style code. CSharpier formats it like
  everything else, but do not restructure its logic; `.editorconfig` keeps analyzers quiet there.

## Working agreements

`.notes/` holds the working notes, kept up to date as the work goes, and `docs/` the documentation
for contributors. The notes, long and written to all the time, are deliberately not in `.claude/`,
which Claude Code protects: every write there asks for permission. The rules below in
`.claude/rules/` are the exception, short and written seldom, since a session loads them by itself.

- **Project knowledge** — the workflow decisions, the traps and the parked ideas found while
  working — is in `.claude/rules/`: `workflow.md` is always loaded, the others with the files they
  are about (`ui.md`, `installation.md`). Record new durable knowledge there, not in a local
  memory, so that every session, a cloud one too, has it; keep it short, since it is loaded.
- **`.notes/MODERNIZATION.md` holds the open issues and the findings** from the modernization work:
  what is deferred and why, what is known to be wrong, and the git and Terminal.Gui traps met on the
  way. Read it before starting anything substantial, and add to it (or close items) as work lands.
- **`.notes/USABILITY.md` is the usability review**: the findings by principle (safety,
  discoverability, consistency, feedback, workflow fit) and the ranked proposals. Check a new command or key against
  it — above all, that a slip of the finger cannot push, pull or lose work.
- Modernizing this codebase, fixing bugs, adding tests and improving maintainability is the
  active goal — but keep changes reviewable. Prefer a series of focused commits over one
  sweeping refactor, especially around `BranchStructureService` and `RepoView`.
- **Commit as the work gets done, without asking**: each finished subtask as a commit of its own,
  once `scripts/test` passes, so that the git log and its diffs are the review. Pushing the feature
  branch is fine, and a cloud session pushes it as it goes ("Cloud sessions"). `dev` moves only
  through merges made when the user asks, and the notes of a release, and `main` only by the Release
  workflow.
- When behavior visible to users changes, check whether `gmd/doc/help.md` (which `?` opens on
  GitHub, at the commit gmd was built from: `Project.HelpUrl`, `Cui/App/HelpPage.cs`) needs updating
  too, and the known limits under *Is Gmd for You?* in the README when one of them is lifted. The
  development half of the old README is `docs/CONTRIBUTING.md`.
