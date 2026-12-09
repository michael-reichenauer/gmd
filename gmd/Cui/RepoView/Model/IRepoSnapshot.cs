using gmd.Cui.Graphs;
using gmd.Server;

namespace gmd.Cui.RepoView.Model;

// The repo as the log view shows it at one moment, with the graph drawn from it and the cursor's
// row: a snapshot, which every refresh, show and hide replaces, and which the menus are made with.
// The command classes, made once, read the one shown when they run, see CommandContext.
interface IRepoSnapshot
{
    Repo Repo { get; }
    string Path { get; }
    Status Status { get; }

    Graph Graph { get; }

    int CurrentIndex { get; }
    Commit RowCommit { get; }
    Branch RowBranch { get; }

    string CurrentAuthor { get; }
    IReadOnlyList<Branch> GetCommitBranches(bool isAll);

    // The shows and hides Backspace can undo, and what the last search found, both of which
    // outlive this snapshot, see IRepoSnapshotHost
    ShownHistory ShownHistory { get; }
    SearchMatches SearchMatches { get; }

    // The hidden branches with something not yet seen, see HiddenNews
    IReadOnlyList<HiddenBranchNews> HiddenNews { get; }
}
