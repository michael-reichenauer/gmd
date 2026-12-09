using gmd.Cui.Graphs;
using gmd.Cui.RepoView.Model;
using gmd.Server;

namespace gmd.Cui.RepoView;

// What a snapshot reads from the log view it is shown in, RepoView: the cursor's row, and what
// outlives the snapshot, which every refresh replaces.
interface IRepoSnapshotHost
{
    int CurrentIndex { get; }

    // The branches shown before each show and hide, for Backspace to go back to
    ShownHistory ShownHistory { get; }

    // What the last search found, for n and Shift-N
    SearchMatches SearchMatches { get; }

    // The hidden branches with something not yet seen, see HiddenNews
    IReadOnlyList<HiddenBranchNews> HiddenNews { get; }
}

class RepoSnapshot : IRepoSnapshot
{
    readonly IRepoSnapshotHost host;
    readonly IServer server;
    readonly Repo serverRepo;

    internal RepoSnapshot(IRepoSnapshotHost host, Repo serverRepo, IGraphCreator graphService, IServer server)
    {
        this.host = host;
        this.serverRepo = serverRepo;
        this.server = server;

        this.Graph = graphService.Create(serverRepo);
    }

    public string Path => serverRepo.Path;
    public Status Status => serverRepo.Status;

    public Repo Repo => serverRepo;
    public Graph Graph { get; init; }

    public Commit RowCommit => serverRepo.ViewCommits[CurrentIndex];
    public Branch RowBranch => serverRepo.BranchByName[RowCommit.BranchName];

    public int CurrentIndex => Math.Min(host.CurrentIndex, serverRepo.ViewCommits.Count - 1);

    public IReadOnlyList<Branch> GetCommitBranches(bool isAll) => server.GetCommitBranches(Repo, RowCommit.Id, isAll);

    public string CurrentAuthor => serverRepo.CurrentAuthor;

    public ShownHistory ShownHistory => host.ShownHistory;
    public SearchMatches SearchMatches => host.SearchMatches;
    public IReadOnlyList<HiddenBranchNews> HiddenNews => host.HiddenNews;
}
