using gmd.Common;
using gmd.Cui.App;
using gmd.Cui.Commits;
using gmd.Cui.Common;
using gmd.Cui.Login;
using gmd.Git;
using gmd.Installation;
using gmd.Server;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace gmd.Cui.RepoView;

interface IRepoView
{
    View View { get; }
    View DetailsView { get; }
    View ApplicationBarView { get; }
    View KeyHintView { get; }
    int CurrentIndex { get; }
    Selection Selection { get; }

    // The shown repo, which is an immutable snapshot replaced on every refresh, so a command that
    // refreshes and then needs the repo has to read this again after.
    IRepoSnapshot Snapshot { get; }

    // The branches shown before each show and hide, for Backspace to go back to. Kept here since the
    // snapshot and its menus are replaced on every refresh, and this has to outlive them.
    ShownHistory ShownHistory { get; }

    // What the last search found, for n and Shift-N, kept here for the same reason
    SearchMatches SearchMatches { get; }

    // The hidden branches with something not yet seen, see HiddenNews
    IReadOnlyList<HiddenBranchNews> HiddenNews { get; }

    // The hidden branches with something new have been looked at, listed, and so are news no more
    void MarkHiddenNewsSeen(IReadOnlyList<HiddenBranchNews> looked);

    Task<Result> ShowInitialRepoAsync(string path);
    Task<Result> ShowRepoAsync(string path);
    void UpdateRepoTo(Repo repo, string branchName = "");

    // The repo shown with the cursor on the commit, on that row of the view when one is given, e.g.
    // near the top, above a dialog over the log, rather than wherever scrolling the least puts it
    void UpdateRepoToAtCommit(Repo repo, string commitId, int viewRow = -1);
    void Refresh(string addName = "", string commitId = "");
    Task RefreshAsync(string addName = "", string commitId = "");
    void RefreshAndCommit(string addName = "", string commitId = "", IReadOnlyList<Server.Commit>? commits = null);
    void RefreshAndFetch(string addName = "", string commitId = "");
    void ToggleDetails();
    void ShowFilter();
    void ClearSelection();

    // Sizes the log, the details pane and the key-hint line to what is shown, e.g. after the key
    // hints were turned on or off in the config
    void UpdateLayout();

    // The bar at the top, whose clicks the start page handles until a repo is shown
    IApplicationBar ApplicationBar { get; }

    // The start page, shown in place of the log until a repo is: while it is shown, its keys are the
    // ones on the key-hint line, and it is redrawn with the line, as the log is
    void SetStartPage(View page, Func<IReadOnlyList<KeyHint>> hints);
}

// The main log view: the list of commits with the branch graph, the commit details below it, the
// application bar above it and the key-hint line at the bottom. It owns the shown repo, i.e. reading it, refreshing it when git or
// the working folder changes, and drawing the page the user is looking at.
//
// What the user does to it is in RepoViewInput (the keys and mouse buttons) and in the command
// classes it dispatches to; where the hoovered branch is, is in Hoover.
class RepoView : IRepoView, IRepoViewInputHost
{
    static readonly TimeSpan fetchInterval = TimeSpan.FromMinutes(5);

    // How many times a refresh reads the repo when something else is shown while it reads, see
    // ShowRefreshedRepoAsync
    const int MaxReads = 3;

    // How often the other worktrees' changes are re-read. Their folders are not watched — a
    // worktree nested in this one is even excluded from the watcher, so a build there cannot storm
    // this gmd — so this is what turns the top bar marker yellow while someone edits in one. They
    // are also read once right after a repo is shown: the repo is read without them, so that a
    // status run in a large worktree never delays showing it, and this fills them in moments later.
    static readonly TimeSpan worktreeStatusInterval = TimeSpan.FromSeconds(30);

    readonly IServer server;
    readonly Func<IRepoView, Repo, IRepoSnapshot> newSnapshot;
    readonly Func<IRepoSnapshot, CommandContext, IRepoViewMenus> newMenuService;
    readonly Config config;
    readonly IUpdater updater;
    readonly IRepoConfigService repoConfig;
    readonly IBranchColorService branchColors;
    readonly IProgress progress;
    readonly ICommitDetailsView commitDetailsView;
    readonly IApplicationBar applicationBarView;
    readonly IFilterDlg filterDlg;
    readonly ContentView commitsView;
    readonly KeyHintBar keyHintBar;
    readonly IStatusLine status;
    readonly IRepoWriter repoWriter;
    readonly Hoover hoover = new Hoover();
    readonly ShownHistory shownHistory = new();

    // What WithNewBranchesShown showed, said with the notes of the repo it is shown in
    string? newBranchesNote;
    const int MaxNewBranchesShown = 20;
    readonly SearchMatches searchMatches = new();
    readonly CurrentBranchShown currentBranchShown = new();
    readonly ForcePushNotes forcePushNotes = new();
    readonly MergedOnOriginNotes mergedOnOriginNotes = new();
    IReadOnlyList<HiddenBranchNews> hiddenNews = [];
    readonly RepoViewInput input;

    // What the command classes work with, and the command classes, made once with the view
    readonly CommandContext commands;

    // State data
    IRepoSnapshot repo; // Is set once the repo has been retrieved the first time in ShowRepo().
    ICommitCommands CommitCmds => commands.CommitCmds;
    IRepoViewMenus menuService = null!;

    // The reads running, and whether one is still right to show when it is done, see RepoReads
    readonly RepoReads reads = new();

    // A change that came while the repo was being read, or while the search was up, which is looked
    // at again once a repo is shown, see OnRefreshRepo
    Server.ChangeEvent? pendingRepoChange;
    Server.ChangeEvent? pendingStatusChange;
    bool isShowDetails = false;
    bool isShowFilter;
    bool isFetchFailing = false;
    View? startPage;
    Func<IReadOnlyList<KeyHint>>? startHints;

    internal RepoView(
        IServer server,
        IRepoWriter repoWriter,
        Func<IRepoView, Repo, IRepoSnapshot> newSnapshot,
        Func<CommandContext, IRepoCommands> newRepoCommands,
        Func<CommandContext, ICommitCommands> newCommitCommands,
        Func<CommandContext, IBranchCommands> newBranchCommands,
        Func<CommandContext, IBranchCreateCommands> newCreateCommands,
        Func<CommandContext, IBranchPushPullCommands> newPushPullCommands,
        Func<CommandContext, IWorktreeCommands> newWorktreeCommands,
        Func<CommandContext, IUndoCommands> newUndoCommands,
        Func<IRepoSnapshot, CommandContext, IRepoViewMenus> newMenuService,
        Config config,
        IUpdater updater,
        IRepoConfigService repoConfig,
        IBranchColorService branchColors,
        IProgress progress,
        ICommitDetailsView commitDetailsView,
        IApplicationBar applicationBarView,
        IFilterDlg filterDlg,
        IUnicodeSetsDlg charDlg,
        IStatusLine status
    )
        : base()
    {
        this.status = status;
        this.server = server;
        this.newSnapshot = newSnapshot;
        this.newMenuService = newMenuService;
        this.config = config;
        this.updater = updater;
        this.repoConfig = repoConfig;
        this.branchColors = branchColors;
        this.progress = progress;
        this.commitDetailsView = commitDetailsView;
        this.applicationBarView = applicationBarView;
        this.filterDlg = filterDlg;
        commitsView = new ContentView(OnGetContent)
        {
            IsLetterArrows = true,
            X = 0,
            Y = 2,
            Width = Dim.Fill(),
            Height = Dim.Fill(),
            IsFocus = true,
            IsShowCursor = false,
            IsScrollMode = false,
            IsHighlightCurrentIndex = false,
            IsCustomShowSelection = true,
        };
        commitsView.CurrentIndexChange += () => OnCurrentIndexChange();
        keyHintBar = new KeyHintBar(GetKeyHints, () => status.Current);
        status.Changed += OnStatusChanged;

        this.repoWriter = repoWriter;
        commands = new CommandContext(this, server, progress, status);
        repo = newSnapshot(this, Server.Repo.Empty);
        commands.RepoCmds = newRepoCommands(commands);
        commands.CommitCmds = newCommitCommands(commands);
        commands.BranchCmds = newBranchCommands(commands);
        commands.CreateCmds = newCreateCommands(commands);
        commands.PushPullCmds = newPushPullCommands(commands);
        commands.WorktreeCmds = newWorktreeCommands(commands);
        commands.UndoCmds = newUndoCommands(commands);
        input = new RepoViewInput(this, commitsView, commitDetailsView, applicationBarView, charDlg, hoover, status);

        server.RepoChange += OnRefreshRepo;
        server.StatusChange += OnRefreshStatus;
    }

    public View View => commitsView;
    public View DetailsView => commitDetailsView.View;
    public View ApplicationBarView => applicationBarView.View;
    public View KeyHintView => keyHintBar;
    public IApplicationBar ApplicationBar => applicationBarView;

    public int CurrentIndex => commitsView.CurrentIndex;

    public Selection Selection => commitsView.Selection;

    // What RepoViewInput needs from the view, see IRepoViewInputHost. The snapshot and the menus
    // are replaced every time a repo is shown, the command classes are made once.
    public IRepoSnapshot Snapshot => repo;
    public ShownHistory ShownHistory => shownHistory;
    public SearchMatches SearchMatches => searchMatches;
    public IReadOnlyList<HiddenBranchNews> HiddenNews => hiddenNews;
    public IRepoViewMenus Menus => menuService;
    public CommandContext Commands => commands;

    public void ClearSelection() => commitsView.ClearSelection();

    // Said when the updater has installed a new version by itself, while gmd runs
    static void ShowUpdated(Version version) =>
        UI.Post(() =>
        {
            UI.InfoMessage(
                "Restart for New Version ",
                $"Gmd has been updated to: {version}\n"
                    + "and the new version will run at next starts.\n\n"
                    + "Restart gmd if you want to run the updated version now."
            );
        });

    public async Task<Result> ShowInitialRepoAsync(string path)
    {
        // Here rather than in the constructor, which runs before the config is read
        UpdateLayout();
        if (await ShowRepoAsync(path) is Error e)
            return e;
        UI.AddTimeout(fetchInterval, () => FetchFromRemote());
        UI.AddTimeout(worktreeStatusInterval, () =>
        {
            UpdateWorktreesStatus();
            return true;
        });
        updater.StartCheckUpdatesRegularly(ShowUpdated).RunInBackground();

        input.Register();
        return Result.Ok;
    }

    public async Task<Result> ShowRepoAsync(string path)
    {
        var rootDirResult = server.RootPath(path);
        if (rootDirResult is not string rootDir)
            return rootDirResult.Error;
        Log.Info($"Show repo for '{path}' ({rootDir})");

        var branches = repoConfig.Get(rootDir).Branches;
        if (await ShowNewRepoAsync(rootDir, branches) is Error e)
            return e;
        shownHistory.Clear(); // What another repo showed is nothing to go back to here
        searchMatches.Clear();
        hoover.Clear(); // A branch of the same name in another repo is another branch
        isFetchFailing = false; // Said once per repo, see FetchBestEffortAsync
        TellOfHiddenBranches();
        FetchFromRemote();

        RememberRepoPaths(rootDir);

        return Result.Ok;
    }

    // The first repository with hidden branches says so, once, see HiddenBranchesTip
    void TellOfHiddenBranches()
    {
        if (config.IsHiddenBranchesTold || HiddenBranchesTip.Of(repo.Repo) is not string tip)
            return;

        status.Tip(tip);
        config.Set(c => c.IsHiddenBranchesTold = true);
    }

    public void UpdateRepoTo(Repo serverRepo, string branchName = "")
    {
        var t = Timing.Start();
        ShowRepo(serverRepo);

        ScrollToBranch(branchName);
        Log.Info($"Showed {t} {serverRepo} with '{branchName}'");
    }

    public void UpdateRepoToAtCommit(Server.Repo repo, string commitId, int viewRow = -1)
    {
        var t = Timing.Start();
        ShowRepo(repo);

        ScrollToCommit(commitId, viewRow);
        Log.Info($"Showed {t} {repo} with '{commitId}'");
    }

    public void Refresh(string addName = "", string commitId = "") => RefreshAsync(addName, commitId).RunInBackground();

    public Task RefreshAsync(string addName = "", string commitId = "") =>
        ShowRefreshedRepoAsync(addName, commitId, false);

    public void RefreshAndCommit(
        string addName = "",
        string commitId = "",
        IReadOnlyList<Server.Commit>? commits = null
    )
    {
        UI.Post(async () =>
        {
            await ShowRefreshedRepoAsync(addName, commitId, false);

            // After what may have left changes to commit, e.g. a merge or a cherry pick, for the user
            // to commit. What committed them itself, a squash, leaves nothing, and 'Nothing to
            // commit' would then be said about a commit nobody asked for.
            if (!repo.Repo.Status.IsOk)
                CommitCmds.Commit(false, commits);
        });
    }

    public void RefreshAndFetch(string addName = "", string commitId = "") =>
        ShowRefreshedRepoAsync(addName, commitId, true).RunInBackground();

    public void ShowFilter()
    {
        isShowFilter = true;
        // The results are shown in the log, with no cursor since the keys are the search field's, and
        // the log is what they act on once the search closes, so not the details if Tab moved there
        if (commitDetailsView.View.IsFocus)
            ToggleDetailsFocus();
        commitsView.IsHideCursor = true;
        commitsView.SetNeedsDraw();

        var orgRepo = repo.Repo;
        var orgCommit = repo.RowCommit;
        var selected = filterDlg.Show(repo.Repo, r => ShowFilteredRepo(r), commitsView);

        // Show Commits view normal again
        isShowFilter = false;
        commitsView.IsHideCursor = false;
        commitsView.SetFocus();
        commitsView.SetNeedsDraw();

        if (selected is SearchPick pick)
        { // A commit was picked. It is shown with its branch as any branch is shown, so that
            // Backspace undoes that, and what the search found is kept for n and Shift-N.
            ShowRepo(orgRepo);
            if (pick.MatchIds.Count > 0)
                searchMatches.Set(pick.Filter, pick.MatchIds, pick.Commit.Id);
            else
                searchMatches.Clear();
            commands.BranchCmds.ShowBranch(pick.Commit.BranchName, pick.Commit.Id);
        }
        else
        { // A search given up on is not one to go on with
            searchMatches.Clear();
            var t = Timing.Start();
            ShowRepo(orgRepo);
            ScrollToCommit(orgCommit.Id);
            Log.Info($"Showed {t} {orgRepo}");
        }
    }

    void ShowFilteredRepo(Server.Repo serverRepo)
    {
        var t = Timing.Start();
        ShowRepo(serverRepo);
        Log.Info($"Showed {t} {serverRepo}");
    }

    public void ToggleDetails()
    {
        isShowDetails = !isShowDetails;
        UpdateLayout();

        if (isShowDetails)
        {
            OnCurrentIndexChange();
        }
        else
        {
            commitsView.IsFocus = true;
            commitDetailsView.View.IsFocus = false;
        }
    }

    // From the bottom up: the key-hint line when it is turned on, the details pane when it is
    // shown, and the log filling the rest below the application bar
    public void UpdateLayout()
    {
        var hintsHeight = config.ShowKeyHints ? 1 : 0;
        var detailsHeight = isShowDetails ? CommitDetailsView.ContentHeight : 0;

        keyHintBar.Visible = IsKeyHintBarShown;
        commitsView.Height = Dim.Fill(detailsHeight + hintsHeight);
        commitDetailsView.View.Y = Pos.AnchorEnd(CommitDetailsView.ContentHeight + hintsHeight);
        commitDetailsView.View.Height = detailsHeight;
        UpdateRowName();

        commitsView.SetNeedsDraw();
        commitDetailsView.View.SetNeedsDraw();
        keyHintBar.SetNeedsDraw();
    }

    // The commit on the row and its branch are named first on the key-hint line, and in the
    // application bar when the line is turned off
    void UpdateRowName()
    {
        if (repo.CurrentIndex < 0 || repo.CurrentIndex >= repo.Repo.ViewCommits.Count)
            return; // No repo shown yet

        applicationBarView.SetRow(config.ShowKeyHints ? Text.Empty : KeyHints.RowName(repo));
    }

    // A status message is shown on the key-hint line, and over the last row of the log when the key
    // hints are turned off, which is the one time the line is shown for it alone. The hints are for a
    // repo that is shown, or for the start page while it is, and for nothing before either is.
    bool IsKeyHintBarShown => status.Current != null || (config.ShowKeyHints && (IsRepoShown || IsStartPageShown));

    bool IsRepoShown => repo.Repo.Path != "";
    bool IsStartPageShown => !IsRepoShown && startPage?.Visible == true;

    public void SetStartPage(View page, Func<IReadOnlyList<KeyHint>> hints)
    {
        startPage = page;
        startHints = hints;
        UpdateLayout();
    }

    // The line is shown and drawn for a message, and put back when the message has been shown long
    // enough, which nothing else would redraw it for
    void OnStatusChanged()
    {
        UI.OnMainLoop(() =>
        {
            UpdateStatusLine();
            UI.AddTimeout((status.Current?.Duration ?? StatusLine.Duration) + TimeSpan.FromMilliseconds(100), () =>
            {
                UpdateStatusLine();
                return false;
            });
        });
    }

    void UpdateStatusLine()
    {
        keyHintBar.Visible = IsKeyHintBarShown;
        keyHintBar.SetNeedsDraw();
        commitsView.SetNeedsDraw(); // The row under the line, when it was shown over the log
        startPage?.SetNeedsDraw(); // ... or over the start page
    }

    IReadOnlyList<KeyHint> GetKeyHints()
    {
        if (isShowFilter)
            return KeyHints.ForFilter();
        if (IsStartPageShown)
            return startHints!();
        if (repo.CurrentIndex < 0 || repo.CurrentIndex >= repo.Repo.ViewCommits.Count)
            return []; // No repo shown yet

        return KeyHints.For(repo, hoover, Selection, isShowDetails);
    }

    public void ToggleDetailsFocus()
    {
        if (!isShowDetails)
            return;

        // Shift focus (unfortunately SetFocus() does not seem to work), so the log keeps getting the
        // keys, and forwards those that scroll to the details, see RepoViewInput.ScrollDetails
        commitsView.IsFocus = !commitsView.IsFocus;
        commitDetailsView.View.IsFocus = !commitDetailsView.View.IsFocus;

        commitDetailsView.View.SetNeedsDraw();
        commitsView.SetNeedsDraw();
    }

    // A change is shown by reading the repo again, unless the repo shown was read after the change
    // was told of, see ChangeEvent.IsSeenBy. This used to take every change told of within half a
    // second of a read as seen, which lost a change made in that time, e.g. by a fetch in another
    // terminal, until something else changed. And a change told of while a read was running, or while
    // the search was up, was dropped outright; it is kept now, and looked at again once a repo is
    // shown (ShowChangesMadeMeanwhile).
    void OnRefreshRepo(Server.ChangeEvent e)
    {
        UI.AssertOnUIThread();
        if (e.IsSeenBy(repo.Repo))
            return;
        if (reads.IsReadingRepo || isShowFilter)
        {
            pendingRepoChange = e;
            return;
        }

        ShowRefreshedRepoAsync("", "").RunInBackground();
    }

    // The same for a file in the working folder, which only the status is read again for. A status
    // read does not move RepoTimeStamp, so a change one already saw can cost one more, which is cheap.
    void OnRefreshStatus(Server.ChangeEvent e)
    {
        UI.AssertOnUIThread();
        if (e.IsSeenBy(repo.Repo))
            return;
        if (reads.IsReading || isShowFilter)
        {
            pendingStatusChange = e;
            return;
        }

        ShowUpdatedStatusRepoAsync(e).RunInBackground();
    }

    // Looks again at a change that came while the repo was being read or the search was up, now
    // that a repo is shown: the read may have seen it, or not. Posted, so that it runs after what is
    // showing the repo has finished.
    void ShowChangesMadeMeanwhile()
    {
        if (pendingRepoChange == null && pendingStatusChange == null)
            return;

        UI.Post(() =>
        {
            var (repoChange, statusChange) = (pendingRepoChange, pendingStatusChange);
            (pendingRepoChange, pendingStatusChange) = (null, null);

            // Reading the repo reads the status too, so the status is only for when it is not read
            if (repoChange != null && !repoChange.IsSeenBy(repo.Repo))
                OnRefreshRepo(repoChange);
            else if (statusChange != null)
                OnRefreshStatus(statusChange);
        });
    }

    // The timer tick, and the read after a repo is shown: only while there are other worktrees,
    // and never over an update in progress
    void UpdateWorktreesStatus()
    {
        UI.AssertOnUIThread();
        if (reads.IsReading)
            return;
        if (!repo.Repo.OtherWorktrees().Any())
            return;

        ShowUpdatedWorktreesRepoAsync().RunInBackground();
    }

    // No progress shown, nothing is waited for; and the repo is only replaced when a worktree
    // changed, so an idle gmd is not redrawn every tick
    async Task ShowUpdatedWorktreesRepoAsync()
    {
        using var busy = UI.Busy();
        var shown = repo.Repo;
        var viewRepoResult = await server.GetUpdatedWorktreesRepoAsync(shown);
        if (viewRepoResult is not Server.Repo viewRepo)
        {
            Log.Warn($"Failed to update worktrees, {viewRepoResult.Error}");
            return;
        }
        if (repo.Repo != shown || viewRepo.Worktrees.SequenceEqual(shown.Worktrees))
            return;

        ShowRepo(viewRepo);
        Log.Info($"Showed updated worktrees {viewRepo}");
    }

    // The read after a repo is shown of which branches deleted on origin were merged there, which git
    // does not say (Repo.MergedOnOrigin): only while a branch is not known yet, since that is a git
    // command each, and never over an update in progress
    void UpdateMergedOnOrigin()
    {
        UI.AssertOnUIThread();
        if (reads.IsReading || !server.HasUnknownMergedOnOrigin(repo.Repo))
            return;

        ShowMergedOnOriginRepoAsync().RunInBackground();
    }

    // As for the worktrees: nothing is waited for, and the repo is only replaced when something
    // was found and nothing else was shown meanwhile
    async Task ShowMergedOnOriginRepoAsync()
    {
        using var busy = UI.Busy();
        var shown = repo.Repo;
        var viewRepoResult = await server.GetMergedOnOriginRepoAsync(shown);
        if (viewRepoResult is not Server.Repo viewRepo)
        {
            Log.Warn($"Failed to read the branches merged on origin, {viewRepoResult.Error}");
            return;
        }
        if (repo.Repo != shown || viewRepo.MergedOnOrigin.Count == shown.MergedOnOrigin.Count)
            return;

        ShowRepo(viewRepo);
        Log.Info($"Showed the branches merged on origin {viewRepo}");
    }

    (IEnumerable<Text> rows, int total) OnGetContent(int firstIndex, int count, int currentIndex, int width)
    {
        // The current row can have moved without the hoover following it, e.g. when a command
        // scrolled the view, so let the hoover follow the new row or be given up.
        if (hoover.FollowCurrentIndex(currentIndex, repo.Graph.GetRowBranches(repo.CurrentIndex)))
        {
            commitsView.SetNeedsDraw();
        }

        var page = repoWriter.ToPage(
            repo,
            firstIndex,
            count,
            currentIndex,
            hoover.BranchPrimaryName,
            hoover.RowIndex,
            width,
            Selection
        );

        // Whatever redraws the log may have changed what the keys do, so the hints follow it, once the
        // log is drawn: Terminal.Gui marks every view drawn once a draw is done, and the line is drawn
        // before the log, which it is added after
        UI.Post(keyHintBar.SetNeedsDraw);
        return (page, repo.Repo.ViewCommits.Count);
    }

    async Task<Result> ShowNewRepoAsync(string path, IReadOnlyList<string> showBranches)
    {
        using (progress.Show())
        {
            var t = Timing.Start();
            // Shown whatever was shown meanwhile, since it is the repo the user asked for
            var (viewRepoResult, _) = await ReadRepoAsync(path, showBranches);
            if (viewRepoResult is not Server.Repo viewRepo)
                return viewRepoResult.Error;

            viewRepo = WithCurrentBranchShown(viewRepo);
            viewRepo = WithNewBranchesShown(viewRepo);
            ShowRepo(viewRepo);
            Log.Info($"Showed {t} {viewRepo}");
            UpdateWorktreesStatus();
            UpdateMergedOnOrigin();
            return Result.Ok;
        }
    }

    async Task ShowRefreshedRepoAsync(string addBranchName, string commitId, bool isAwaitFetch = false)
    {
        using (progress.Show(isAwaitFetch))
        {
            Log.Info($"show refreshed repo with {addBranchName} ...");

            var t = Timing.Start();

            // Read again while something was shown during the read, which what it read would undo,
            // see RepoReads; read with the branches shown now, and from the repo shown now. A few
            // times at most, then the last read is shown, so that one show after another cannot keep
            // the log from being refreshed.
            Server.Repo viewRepo;
            for (var count = 1; ; count++)
            {
                var branchNames = repo.Repo.ViewBranches.Select(b => b.Name).ToList();
                if (addBranchName != "")
                    branchNames.Add(addBranchName);

                var (viewRepoResult, isOvertaken) = await ReadRepoAsync(repo.Repo.Path, branchNames);
                if (viewRepoResult is not Server.Repo read)
                {
                    UI.ErrorMessage($"Failed to refresh:\n{viewRepoResult.Error}");
                    return;
                }

                viewRepo = read;
                if (!isOvertaken || count == MaxReads)
                    break;
                Log.Info("Read again, since a repo was shown while this one was read");
            }

            viewRepo = WithCurrentBranchShown(viewRepo);
            viewRepo = WithNewBranchesShown(viewRepo);
            ShowRepo(viewRepo);
            UpdateWorktreesStatus();
            UpdateMergedOnOrigin();

            if (commitId != "")
            {
                ScrollToCommit(commitId);
            }
            else if (addBranchName != "")
            {
                ScrollToBranch(addBranchName);
            }

            Log.Info($"Showed {t} {viewRepo}");
            if (isAwaitFetch)
            {
                await FetchBestEffortAsync(isAsked: true);
            }
        }

        if (!isAwaitFetch)
        {
            FetchBestEffortAsync().RunInBackground();
        }
    }

    async Task ShowUpdatedStatusRepoAsync(Server.ChangeEvent change)
    {
        if (isShowFilter)
        { // Looked at again once the search is closed, see ShowChangesMadeMeanwhile
            pendingStatusChange = change;
            return;
        }

        using (progress.Show())
        {
            var t = Timing.Start();
            var read = reads.StartStatus();
            Result<Server.Repo> viewRepoResult;
            try
            {
                viewRepoResult = await server.GetUpdateStatusRepoAsync(repo.Repo);
            }
            finally
            {
                reads.End(read);
            }
            if (viewRepoResult is not Server.Repo viewRepo)
            {
                UI.ErrorMessage($"Failed to update status:\n{viewRepoResult.Error}");
                return;
            }

            // The status of the repo shown when the read started, whose commits it would put back
            // over a repo shown meanwhile: the change is looked at again with that one, which may
            // have read it already
            if (reads.IsOvertaken(read))
            {
                UI.Post(() => OnRefreshStatus(change));
                return;
            }

            ShowRepo(viewRepo);
            Log.Info($"Showed {t} {viewRepo}");
        }
    }

    // The current branch is shown once it has become current, e.g. checked out in a terminal, see
    // CurrentBranchShown. Not scrolled to, since this is mostly a refresh the user did not ask for.
    Server.Repo WithCurrentBranchShown(Server.Repo viewRepo)
    {
        var name = currentBranchShown.ToShow(viewRepo);
        if (name == "")
            return viewRepo;

        Log.Info($"Show '{name}', which has become current");
        return server.ShowBranch(viewRepo, name, false);
    }

    // The branches new to the user are shown as they come, when the repo is set to, rather than told
    // of by the ✦, see RepoConfig.ShowNewBranches. Not scrolled to, as the current branch above, but
    // recorded for undo, so that Backspace hides them again, and said, with the notes of ShowRepo,
    // which would otherwise write over it. More than a log can take at once are left to the ✦, as
    // news, rather than shown unasked.
    Server.Repo WithNewBranchesShown(Server.Repo viewRepo)
    {
        var config = repoConfig.Get(viewRepo.Path);
        if (!config.ShowNewBranches || viewRepo.Filter != "")
            return viewRepo;

        var seen = Cui.RepoView.HiddenNews.Seen(viewRepo, config.SeenTips, config.IsSeenTipsForAll);
        var names = Cui.RepoView.HiddenNews.NewBranches(viewRepo, seen);
        if (names.Count == 0 || names.Count > MaxNewBranchesShown)
            return viewRepo;

        Log.Info($"Show new branches: {string.Join(", ", names)}");
        var before = viewRepo.ViewBranches.Select(b => b.Name).ToList();
        var shown = server.SetShownBranches(viewRepo, before.Concat(names).ToList());
        var after = shown.ViewBranches.Select(b => b.Name).ToList();
        var nice = names.Select(n => viewRepo.BranchByName[n].NiceNameUnique).ToList();
        shownHistory.Add(before, after, "Show", nice.Count == 1 ? $"New '{nice[0]}'" : "New Branches");
        newBranchesNote =
            nice.Count == 1 ? $"Showed new branch {nice[0]}"
            : nice.Count <= 3 ? $"Showed new branches {string.Join(", ", nice)}"
            : $"Showed {nice.Count} new branches";
        return shown;
    }

    void ShowRepo(Server.Repo serverRepo)
    {
        reads.Shown();
        repo = newSnapshot(this, serverRepo);
        currentBranchShown.Shown(serverRepo);
        menuService = newMenuService(repo, commands);
        hoover.FollowRepo(repo.Graph); // Redrawn below
        keyHintBar.Visible = IsKeyHintBarShown; // Once there is a repo, the hints are for it

        Console.Title = $"{Path.GetFileName(serverRepo.Path).TrimSuffix(".git")} - gmd";

        // Not while a search shows its results, which are not what the user has seen of the branches
        if (serverRepo.Filter == "")
            UpdateHiddenNews(serverRepo);
        applicationBarView.SetRepo(serverRepo, hiddenNews.Count);

        commitsView.SetNeedsDraw();
        OnCurrentIndexChange();

        // Remember shown branch for next restart of program
        if (serverRepo.Filter != "")
            return;

        ShowChangesMadeMeanwhile();

        // A force push on origin looks like new commits on both sides, and a branch squash merged on
        // origin like one not merged, so each is said, once
        var notes = new[] { newBranchesNote, forcePushNotes.Untold(serverRepo), mergedOnOriginNotes.Untold(serverRepo) }
            .OfType<string>()
            .ToList();
        newBranchesNote = null;
        if (notes.Count > 0)
            status.Info(string.Join("; ", notes));

        var names = repo.Repo.ViewBranches.Select(b => b.PrimaryBaseName).Distinct().Take(30).ToList();
        repoConfig.Set(serverRepo.Path, s => s.Branches = names);

        // A new branch keeps the color it is drawn in now, and a branch gone is forgotten
        branchColors.Remember(serverRepo);
    }

    // The shown branches are seen, and what is new on the hidden ones is counted against what was
    void UpdateHiddenNews(Server.Repo serverRepo)
    {
        var config = repoConfig.Get(serverRepo.Path);
        var seen = Cui.RepoView.HiddenNews.Seen(serverRepo, config.SeenTips, config.IsSeenTipsForAll);
        if (!config.IsSeenTipsForAll || !Cui.RepoView.HiddenNews.IsSame(seen, config.SeenTips))
        {
            repoConfig.Set(serverRepo.Path, s =>
            {
                s.SeenTips = seen;
                s.IsSeenTipsForAll = true;
            });
        }

        hiddenNews = Cui.RepoView.HiddenNews.Of(serverRepo, seen);
    }

    // Looking at the list is seeing what is in it, as far as it was when listed: something new since
    // is still news. The repo is not shown again, since this is called from a menu, whose commands
    // hold the repo of when it was made, which a refresh may have replaced since; showing that one
    // would take the log back to it.
    public void MarkHiddenNewsSeen(IReadOnlyList<HiddenBranchNews> looked)
    {
        if (looked.Count == 0)
            return;

        var serverRepo = repo.Repo;
        var seen = Cui.RepoView.HiddenNews.Looked(serverRepo, repoConfig.Get(serverRepo.Path).SeenTips, looked);
        repoConfig.Set(serverRepo.Path, s => s.SeenTips = seen);

        // The news of a search's results would be of the branches the search shows
        var names = looked.Select(n => n.Branch.Name).ToHashSet();
        hiddenNews =
            serverRepo.Filter == ""
                ? Cui.RepoView.HiddenNews.Of(serverRepo, seen)
                : hiddenNews.Where(n => !names.Contains(n.Branch.Name)).ToList();
        applicationBarView.SetRepo(serverRepo, hiddenNews.Count);
    }

    void ScrollToBranch(string branchName)
    {
        if (branchName != "")
        {
            var branch = repo.Repo.ViewBranches.FirstOrDefault(b => b.Name == branchName);
            if (branch != null)
            {
                var tip = repo.Repo.CommitById[branch.TipId];
                commitsView.ShowCurrentIndex(tip.ViewIndex);
            }
        }
    }

    void ScrollToCommit(string commitId, int viewRow = -1)
    {
        var commit = repo.Repo.ViewCommits.FirstOrDefault(c => c.Id == commitId);
        if (commit == null)
            return;

        // The view learns how many rows the repo shown now has only as it draws, and would otherwise
        // scroll within the count it had before, which a branch just shown has added rows to
        commitsView.SetTotalCount(repo.Repo.ViewCommits.Count);
        if (viewRow >= 0)
            commitsView.ShowIndexAt(commit.ViewIndex, viewRow);
        else
            commitsView.ShowCurrentIndex(commit.ViewIndex);
    }

    void OnCurrentIndexChange()
    {
        if (repo.CurrentIndex < 0)
            return;

        UpdateRowName();

        if (isShowDetails)
        {
            var commit = repo.RowCommit;
            commitDetailsView.Set(repo.Repo, commit, repo.Graph.BranchByName(commit.BranchName).B);
        }
    }

    bool FetchFromRemote()
    {
        FetchBestEffortAsync().RunInBackground();
        return true;
    }

    // The fetch runs after every refresh and on a timer, and fails whenever the machine is offline
    // or the repo has no 'origin', so a failure is expected and noted at Debug, not warned about.
    // It is said on the status line, though, since what the log shows of the remote has then gone
    // stale: always when the fetch was asked for (r, F5), and otherwise once, when fetching starts
    // to fail, rather than after every refresh and every five minutes. A repo with no remote
    // branches has nothing to fetch, and is not told so.
    //
    // Only a fetch that was asked for asks for a login, in a dialog. One in the background never
    // raises a dialog by itself: it fails, and says that r asks (LoginAdvice).
    async Task FetchBestEffortAsync(bool isAsked = false)
    {
        Result fetched;
        using (isAsked ? new Disposable(() => { }) : Askpass.NeverAsk())
        {
            fetched = await server.FetchAsync(repo.Repo.Path);
        }
        if (fetched is not Error e)
        {
            isFetchFailing = false;
            return;
        }

        Log.Debug($"Fetch failed: {e.AllMessages()}");
        var isFirstFailure = !isFetchFailing;
        isFetchFailing = true;

        if ((isAsked || isFirstFailure) && repo.Repo.AllBranches.Any(b => b.IsRemote))
            status.Failure($"Fetch failed: {Reason(e)}");
    }

    // What git said, e.g. "Could not resolve host", rather than the whole of the error, which ends
    // with the command line: the first line git prefixed with 'fatal:' or 'error:', or the first. For
    // a failed login, what to do about it instead, which is what the fetch on opening a repo with no
    // ssh agent or credential helper set up says first.
    static string Reason(Error e)
    {
        if (Git.LoginError.Find(e) is Git.LoginError login)
            return LoginAdvice.Of(login);

        var lines = e.AllMessages().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var line = lines.FirstOrDefault(l => l.StartsWith("fatal:") || l.StartsWith("error:"))
            ?? lines.FirstOrDefault();
        return line?.Replace("fatal: ", "").Replace("error: ", "") ?? "";
    }

    void RememberRepoPaths(string path)
    {
        // Remember recent repo paths
        config.Set(s =>
            s.RecentFolders = s
                .RecentFolders.Prepend(path)
                .Distinct()
                .Where(Directory.Exists)
                .Take(Config.MaxRecentFolders)
                .ToList()
        );
    }

    // Reads the repo with the branches given, and whether something was shown while it read, see
    // RepoReads. While the search is up, the repo shown is all there is to read.
    async Task<(Result<Server.Repo>, bool IsOvertaken)> ReadRepoAsync(string path, IReadOnlyList<string> showBranches)
    {
        if (isShowFilter)
            return (repo.Repo, false);

        var read = reads.StartRepo();
        try
        {
            var result = await server.GetRepoAsync(path, showBranches);
            return (result, reads.IsOvertaken(read));
        }
        finally
        {
            reads.End(read);
        }
    }
}
