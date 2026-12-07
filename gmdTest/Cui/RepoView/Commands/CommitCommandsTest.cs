using gmd.Cui.RepoView;
using gmd.Cui.RepoView.Commands;
using gmd.Cui.RepoView.Model;
using gmd.Server;
using gmdTest.Fixtures;

namespace gmdTest.Cui.RepoView.Commands;

// The predicates the commit menu greys its items out with. They are plain functions of the shown
// repo, so they are testable without a view — and worth testing, since Menu.OnCursorDown skips a
// disabled item, so a wrong answer here silently moves every item below it.
//
// 'Uncommit last commit' is the destructive one: it runs 'git reset HEAD~1', so being offered it
// when it should not be is what these are mostly about.
[TestClass]
public class CommitCommandsTest
{
    [TestMethod]
    public async Task TestACommitAheadOfTheRemoteCanBeUncommitted()
    {
        Assert.IsTrue(Commands(await Ahead().ViewRepoAsync()).CanUncommitLastCommit());
    }

    [TestMethod]
    public async Task TestUncommittedChangesBlockUncommittingACommitThatIsAhead()
    {
        Assert.IsFalse(Commands(await Ahead().WithStatus(modified: 1).ViewRepoAsync()).CanUncommitLastCommit());
    }

    // The top commit is on the remote branch, so there is nothing local to take back
    [TestMethod]
    public async Task TestACommitAlreadyOnTheRemoteCannotBeUncommitted()
    {
        Assert.IsFalse(Commands(await Synced().ViewRepoAsync()).CanUncommitLastCommit());
    }

    // A branch that was never pushed has no remote to compare against, so its top commit is always
    // local and can always be taken back
    [TestMethod]
    public async Task TestACommitOnABranchWithNoRemoteCanBeUncommitted()
    {
        Assert.IsTrue(Commands(await LocalOnly().ViewRepoAsync()).CanUncommitLastCommit());
    }

    // Regression test. This used to be offered, because of the operator precedence in
    // CanUncommitLastCommit:
    //
    //     Status.IsOk && c.IsAhead || (!b.IsRemote && b.RemoteName == "")
    //
    // '&&' binds tighter than '||', so the clean working tree was only required of the 'is ahead'
    // half and a branch that was never pushed skipped the check entirely — while its sibling
    // CanUndoCommit, a plain Status.IsOk, refused on the same repo.
    //
    // With changes in the tree the top row is not even a commit, it is the virtual uncommitted one,
    // so the reset would have taken back a row the user was not pointing at.
    [TestMethod]
    public async Task TestUncommittedChangesBlockUncommittingOnABranchWithNoRemoteToo()
    {
        var repo = await LocalOnly().WithStatus(modified: 1).ViewRepoAsync();

        Assert.IsFalse(Commands(repo).CanUncommitLastCommit());
        Assert.IsFalse(Commands(repo).CanUndoCommit(), "As its sibling always has");
    }

    // Characterization, and a separate wart of the same predicate: a repo with no commits still
    // offers it. The 'no commits in view' guard does not catch this, because the empty repo has a
    // virtual commit standing in for the ones it has not got, on a branch with no remote. Left
    // alone — git refuses the reset, so the cost is an item that should have been grey.
    [TestMethod]
    public async Task TestARepoWithNoCommitsStillOffersUncommit()
    {
        Assert.IsTrue(Commands(await new RepoBuilder().EmptyRepo().ViewRepoAsync()).CanUncommitLastCommit());
    }

    // 'Undo commit' rewrites the tree, so it needs one with nothing in it to lose

    [TestMethod]
    public async Task TestUndoCommitNeedsACleanWorkingTree()
    {
        Assert.IsTrue(Commands(await Synced().ViewRepoAsync()).CanUndoCommit());
        Assert.IsFalse(Commands(await Synced().WithStatus(modified: 1).ViewRepoAsync()).CanUndoCommit());
    }

    // 'Undo uncommitted' is the other way round: it needs something to undo
    [TestMethod]
    public async Task TestUndoUncommittedNeedsSomethingToUndo()
    {
        Assert.IsFalse(Commands(await Synced().ViewRepoAsync()).CanUndoUncommitted());
        Assert.IsTrue(Commands(await Synced().WithStatus(modified: 1).ViewRepoAsync()).CanUndoUncommitted());
    }

    // A cherry pick of selected rows picks the newest and the commits down its line to the oldest,
    // oldest first
    [TestMethod]
    public async Task TestTheCommitsToPickAreTheLineFromTheNewestToTheOldest()
    {
        var repo = await TwoLines().ViewRepoAsync("dev");

        var picked = CommitCommands.CommitsToPick(repo, Row(repo, "d2"), Row(repo, "d1"));

        CollectionAssert.AreEqual(
            new[] { "d1", "d2" }.Select(RepoBuilder.Sha).ToList(),
            picked!.Select(c => c.Id).ToList()
        );
    }

    // Rows of two branches are no line: the walk down the newest one's parents never met the oldest,
    // went on past the first commit and threw, which ended gmd
    [TestMethod]
    public async Task TestNoCommitsToPickFromRowsOfTwoBranches()
    {
        var repo = await TwoLines().ViewRepoAsync("dev");

        Assert.IsNull(CommitCommands.CommitsToPick(repo, Row(repo, "c3"), Row(repo, "d1")));
    }

    [TestMethod]
    public async Task TestNoCommitsToPickWithTheUncommittedChangesSelected()
    {
        var repo = await TwoLines().WithStatus(modified: 1).ViewRepoAsync("dev");

        Assert.IsNull(CommitCommands.CommitsToPick(repo, 0, Row(repo, "c3")));
    }

    // The rows picked are one line of another branch's commits, with no merge among them, and with
    // nothing uncommitted for the picks to go over
    [TestMethod]
    public async Task TestWhichRowsAreCherryPicked()
    {
        var repo = await TwoLines().ViewRepoAsync("dev");

        Assert.AreEqual("", CommitCommands.WhyNotCherryPick(repo, Row(repo, "d2"), Row(repo, "d1")));
        Assert.AreEqual(
            "The selected commits are not one line of commits: select the commits of a branch",
            CommitCommands.WhyNotCherryPick(repo, Row(repo, "c3"), Row(repo, "d1"))
        );
        Assert.AreEqual(
            "The selected commits are on the current branch already",
            CommitCommands.WhyNotCherryPick(repo, Row(repo, "c3"), Row(repo, "c2"))
        );

        var changed = await TwoLines().WithStatus(modified: 1).ViewRepoAsync("dev");
        Assert.AreEqual(Why.Changes, CommitCommands.WhyNotCherryPick(changed, Row(changed, "d2"), Row(changed, "d1")));
    }

    // What the reset question says of the commits it takes off the branch, and of origin's copies
    [TestMethod]
    public async Task TestWhatAResetSays()
    {
        var repo = await new RepoBuilder()
            .Commit("c4", "Fourth", "c3")
            .Commit("c3", "Third", "c2")
            .Commit("c2", "Second", "c1")
            .Commit("c1", "Initial")
            .BranchWithRemote("main", "c4", isCurrent: true, remoteTipCommit: "c3", ahead: 1)
            .LocalBranch("dev", "c1")
            .ViewRepoAsync();
        var c = (string name) => repo.CommitById[RepoBuilder.Sha(name)];

        Assert.AreEqual("The commit after it leaves the branch.", CommitCommands.ResetWhat(repo, c("c3")));
        Assert.AreEqual(
            "The 3 commits after it leave the branch.\n2 of them are on origin, which keeps them, and a pull brings them back.",
            CommitCommands.ResetWhat(repo, c("c1"))
        );
    }

    // A range diff is the changes of the commits selected, the oldest one's too, unlike the diff of
    // two commits marked, so its title counts them. Only those of its branch, which the selection is
    // drawn on, not dev's rows between them.
    [TestMethod]
    public async Task TestARangeDiffIsTitledWithTheCommitsOfItsBranch()
    {
        var repo = await TwoLines().ViewRepoAsync("dev");
        Assert.IsTrue(Row(repo, "d2") > Row(repo, "c3") && Row(repo, "d1") < Row(repo, "c1"), "dev is in between");

        Assert.AreEqual(
            "Diff of 3 commits, c1000000 to c3000000",
            CommitCommands.RangeTitle(repo, RepoBuilder.Sha("c3"), RepoBuilder.Sha("c1"))
        );
        Assert.AreEqual(
            "Diff of 2 commits, d1000000 to d2000000",
            CommitCommands.RangeTitle(repo, RepoBuilder.Sha("d2"), RepoBuilder.Sha("d1"))
        );
    }

    static int Row(Repo repo, string name) => repo.CommitById[RepoBuilder.Sha(name)].ViewIndex;

    // main and dev, both from c1
    static RepoBuilder TwoLines() =>
        new RepoBuilder()
            .Commit("c3", "Third", "c2")
            .Commit("d2", "Dev two", "d1")
            .Commit("d1", "Dev one", "c1")
            .Commit("c2", "Second", "c1")
            .Commit("c1", "Initial")
            .BranchWithRemote("main", "c3", isCurrent: true)
            .BranchWithRemote("dev", "d2");

    // The predicates read nothing but the shown repo, so the dialogs and views the constructor takes
    // are never reached
    static CommitCommands Commands(Repo repo) =>
        new CommitCommands(
            FakeRepoView.Context(new FakeRepoSnapshot(repo)),
            null!,
            null!,
            null!,
            null!,
            null!,
            null!,
            null!,
            null!,
            null!
        );

    // A local branch one commit ahead of its remote
    static RepoBuilder Ahead() =>
        new RepoBuilder()
            .Commit("l1", "Local work", "c1")
            .Commit("c1", "Initial")
            .BranchWithRemote("main", "l1", isCurrent: true, remoteTipCommit: "c1", ahead: 1);

    static RepoBuilder Synced() =>
        new RepoBuilder()
            .Commit("c2", "Second", "c1")
            .Commit("c1", "Initial")
            .BranchWithRemote("main", "c2", isCurrent: true);

    static RepoBuilder LocalOnly() =>
        new RepoBuilder()
            .Commit("c2", "Second", "c1")
            .Commit("c1", "Initial")
            .LocalBranch("main", "c2", isCurrent: true);
}
