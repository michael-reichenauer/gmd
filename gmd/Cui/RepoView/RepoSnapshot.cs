using gmd.Cui.Graphs;
using gmd.Cui.RepoView.Model;
using gmd.Server;

namespace gmd.Cui.RepoView;

class RepoSnapshot : IRepoSnapshot
{
    readonly IRepoView repoView;
    readonly IServer server;
    readonly Repo serverRepo;

    internal RepoSnapshot(IRepoView repoView, Repo serverRepo, IGraphCreator graphService, IServer server)
    {
        this.repoView = repoView;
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

    public int CurrentIndex => Math.Min(repoView.CurrentIndex, serverRepo.ViewCommits.Count - 1);

    public IReadOnlyList<Branch> GetCommitBranches(bool isAll) => server.GetCommitBranches(Repo, RowCommit.Id, isAll);

    public string CurrentAuthor => serverRepo.CurrentAuthor;

    public ShownHistory ShownHistory => repoView.ShownHistory;
    public SearchMatches SearchMatches => repoView.SearchMatches;
    public IReadOnlyList<HiddenBranchNews> HiddenNews => repoView.HiddenNews;
}
