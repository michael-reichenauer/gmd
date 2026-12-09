using gmd.Cui.App;
using gmd.Cui.Common;
using gmd.Cui.Common.Content;
using gmd.Server;
using Terminal.Gui.ViewBase;

namespace gmd.Cui.RepoView.Model;

// The log view as the command classes and the menus use it. Here and not above its class, RepoView,
// since the view uses the commands and the menus, which would otherwise use it back: a cycle.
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
