using gmd.Cui.Common.Content;
using gmd.Cui.RepoView.Model;
using gmd.Server;

namespace gmd.Cui.RepoView.Commands;

// The log view as the command classes and the menus use it, through their CommandContext: the repo
// shown, the selection, and showing and refreshing it. Here, beside its users, and not above the
// class implementing it, RepoView, since the view uses the commands and the menus, which would
// otherwise use it back: a cycle. What MainView uses of the view is IRepoView, above RepoView.
interface ICommandView
{
    // The shown repo, which is an immutable snapshot replaced on every refresh, so a command that
    // refreshes and then needs the repo has to read this again after.
    IRepoSnapshot Snapshot { get; }

    Selection Selection { get; }
    void ClearSelection();

    // The hidden branches with something new have been looked at, listed, and so are news no more
    void MarkHiddenNewsSeen(IReadOnlyList<HiddenBranchNews> looked);

    Task<Result> ShowRepoAsync(string path);
    void UpdateRepoTo(Repo repo, string branchName = "");

    // The repo shown with the cursor on the commit, on that row of the view when one is given, e.g.
    // near the top, above a dialog over the log, rather than wherever scrolling the least puts it
    void UpdateRepoToAtCommit(Repo repo, string commitId, int viewRow = -1);
    void Refresh(string addName = "", string commitId = "");
    Task RefreshAsync(string addName = "", string commitId = "");
    void RefreshAndCommit(string addName = "", string commitId = "", IReadOnlyList<Server.Commit>? commits = null);
    void RefreshAndFetch(string addName = "", string commitId = "");

    // The log drawn anew as it is, with no read of the repo, for what is drawn of the view's own
    // state, e.g. the mark of the commit to diff with
    void Redraw();

    void ToggleDetails();
    void ShowFilter();

    // Sizes the log, the details pane and the key-hint line to what is shown, e.g. after the key
    // hints were turned on or off in the config
    void UpdateLayout();
}
