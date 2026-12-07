using gmd.Cui.RepoView;
using gmd.Cui.RepoView.Commands;
using gmd.Cui.RepoView.Model;
using gmd.Server;
using gmdTest.Fixtures;
using gmdTest.Server.Private.Augmented.Private;

namespace gmdTest.Cui.RepoView.Commands;

// What can be pushed and pulled, and which branches 'push all branches' and 'pull all branches'
// act on. These are plain functions of the shown repo, i.e. of the HasLocalOnly / HasRemoteOnly
// flags ViewRepoCreator sets, so they are testable without a view.
//
// The case that matters most is the diverged branch, which has both flags. The current branch can
// be pulled but not pushed, since git rejects a push that is not a fast-forward; any other branch
// can be neither, since gmd updates one it is not on with a fetch, which only fast-forwards.
[TestClass]
public class BranchPushPullCommandsTest
{
    [TestMethod]
    public async Task TestSyncedBranchCanNeitherBePushedNorPulled()
    {
        var repo = await Synced().ViewRepoAsync();

        Assert.IsFalse(BranchPushPullCommands.CanPush(repo));
        Assert.IsFalse(BranchPushPullCommands.CanPushCurrentBranch(repo));
        Assert.IsFalse(BranchPushPullCommands.CanPull(repo));
        Assert.IsFalse(BranchPushPullCommands.CanPullCurrentBranch(repo));
    }

    // A branch rewritten here after it was pushed, e.g. squashed: diverged from origin's, but the old
    // version origin has is nothing to pull, and its push is a force push, which Push All leaves to be
    // asked about on its own
    [TestMethod]
    public async Task TestABranchRewrittenHereIsPushedOnItsOwnAndNotPulled()
    {
        var repo = await LocalRewritesTest.Squashed(new RepoBuilder()).ViewRepoAsync();
        var feature = repo.BranchByName["feature"];

        Assert.IsTrue(BranchPushPullCommands.CanPushCurrentBranch(repo));
        Assert.IsTrue(BranchPushPullCommands.CanPushBranch(repo, feature));
        Assert.IsFalse(BranchPushPullCommands.CanPullCurrentBranch(repo));
        Assert.IsFalse(BranchPushPullCommands.CanPullBranch(repo, feature));
        Assert.IsFalse(BranchPushPullCommands.CanPull(repo));
        Assert.IsFalse(BranchPushPullCommands.CanPush(repo), "Push All has nothing it pushes");
        Assert.AreEqual("feature", BranchPushPullCommands.RewrittenToPush(repo).Single().BranchName);
        Assert.AreEqual(
            "Nothing to pull on 'feature', rewritten here by the rebase: p pushes it with force",
            BranchPushPullCommands.WhyNoPullBranch(repo, feature)
        );
        Assert.AreEqual(
            "'feature' was rewritten here by the rebase: push it with force first (p), then rebase it",
            BranchCommands.WhyNotRebase(repo, feature)
        );
    }

    [TestMethod]
    public async Task TestBranchAheadCanBePushed()
    {
        var repo = await Ahead().ViewRepoAsync();

        Assert.IsTrue(BranchPushPullCommands.CanPush(repo));
        Assert.IsTrue(BranchPushPullCommands.CanPushCurrentBranch(repo));
        Assert.IsFalse(BranchPushPullCommands.CanPull(repo));
        Assert.IsFalse(BranchPushPullCommands.CanPullCurrentBranch(repo));
    }

    [TestMethod]
    public async Task TestBranchBehindCanBePulled()
    {
        var repo = await Behind().ViewRepoAsync();

        Assert.IsFalse(BranchPushPullCommands.CanPush(repo));
        Assert.IsFalse(BranchPushPullCommands.CanPushCurrentBranch(repo));
        Assert.IsTrue(BranchPushPullCommands.CanPull(repo));
        Assert.IsTrue(BranchPushPullCommands.CanPullCurrentBranch(repo));
    }

    // The reason for the '&& !b.HasRemoteOnly' in CanPush: a diverged branch has to be pulled
    // first, so offering a push would only produce a rejected push. Pulling one works here because
    // it is the *current* branch, which goes through 'git pull' and so merges the two sides; a
    // diverged branch that is not current is a different case, see TestPullAllLeavesOutTheDivergedBranch.
    [TestMethod]
    public async Task TestDivergedBranchCanBePulledButNotPushed()
    {
        var repo = await Diverged().ViewRepoAsync();

        Assert.IsFalse(BranchPushPullCommands.CanPush(repo));
        Assert.IsFalse(BranchPushPullCommands.CanPushCurrentBranch(repo));
        Assert.IsTrue(BranchPushPullCommands.CanPull(repo));
        Assert.IsTrue(BranchPushPullCommands.CanPullCurrentBranch(repo));
    }

    // Uncommitted changes block a pull, which git would refuse, but not a push, which sends commits
    // and leaves the changes where they are; the push says so when it is done
    [TestMethod]
    public async Task TestUncommittedChangesBlockPullButNotPush()
    {
        Assert.IsTrue(BranchPushPullCommands.CanPush(await Ahead().WithStatus(modified: 1).ViewRepoAsync()));
        Assert.IsTrue(
            BranchPushPullCommands.CanPushCurrentBranch(await Ahead().WithStatus(modified: 1).ViewRepoAsync())
        );
        Assert.IsFalse(BranchPushPullCommands.CanPull(await Behind().WithStatus(modified: 1).ViewRepoAsync()));
        Assert.IsFalse(
            BranchPushPullCommands.CanPullCurrentBranch(await Behind().WithStatus(modified: 1).ViewRepoAsync())
        );
    }

    // Behind whether or not the changes let it be pulled, which is how Pull All tells a current
    // branch it had to leave from one with nothing to pull
    [TestMethod]
    public async Task TestTheCurrentBranchIsBehindWithChangesToo()
    {
        Assert.IsTrue(BranchPushPullCommands.IsCurrentBranchBehind(await Behind().ViewRepoAsync()));
        Assert.IsTrue(
            BranchPushPullCommands.IsCurrentBranchBehind(await Behind().WithStatus(modified: 1).ViewRepoAsync())
        );
        Assert.IsFalse(BranchPushPullCommands.IsCurrentBranchBehind(await Ahead().ViewRepoAsync()));
        Assert.IsFalse(BranchPushPullCommands.IsCurrentBranchBehind(await LocalOnly().ViewRepoAsync()));
    }

    // A branch with no remote is not published yet, so there is nothing to push it to
    [TestMethod]
    public async Task TestBranchWithNoRemoteCanNotBePushedOrPulled()
    {
        var repo = await LocalOnly().ViewRepoAsync();

        Assert.IsFalse(BranchPushPullCommands.CanPushCurrentBranch(repo));
        Assert.IsFalse(BranchPushPullCommands.CanPullCurrentBranch(repo));
    }

    // A branch not on origin yet is published, by Publish in its branch menu, rather than pushed: its
    // push makes it on origin, for everyone, so 'p' leaves it to Publish, and says so
    [TestMethod]
    public async Task TestABranchNotOnOriginIsPublishedRatherThanPushed()
    {
        var repo = await LocalOnly().ViewRepoAsync();
        var main = repo.BranchByName["main"];

        Assert.IsTrue(BranchPushPullCommands.IsUnpublished(main));
        Assert.IsFalse(BranchPushPullCommands.CanPushBranch(repo, main));
        Assert.IsTrue(BranchPushPullCommands.CanPublishBranch(repo, main));
        Assert.AreEqual(
            "'main' is not on origin yet: Publish in its branch menu publishes it",
            BranchPushPullCommands.WhyNoPushUnpublished(repo, main)
        );

        var synced = await Synced().ViewRepoAsync();
        Assert.IsFalse(BranchPushPullCommands.IsUnpublished(synced.BranchByName["main"]));
        Assert.IsFalse(BranchPushPullCommands.IsUnpublished(synced.BranchByName["origin/main"]));
    }

    // A branch on origin given by its local name, as a right click on its column gives it, has nothing
    // to push when it is synced: it was offered a push, of nothing, by a rule meant for the unpublished
    [TestMethod]
    public async Task TestASyncedBranchByItsLocalNameHasNothingToPush()
    {
        var repo = await Synced().ViewRepoAsync();

        Assert.IsFalse(BranchPushPullCommands.CanPushBranch(repo, repo.BranchByName["main"]));
        Assert.AreEqual(
            "Nothing to push on 'main'",
            BranchPushPullCommands.WhyNoPushBranch(repo, repo.BranchByName["main"])
        );
    }

    // Neither a detached HEAD nor a branch gmd knows only from a merge message is a branch of git's,
    // so neither can be published, and 'p' says why rather than point at Publish
    [TestMethod]
    public async Task TestOnlyAGitBranchIsPublished()
    {
        var detachedRepo = await new RepoBuilder()
            .Commit("c2", "Second", "c1")
            .Commit("c1", "Initial")
            .BranchWithRemote("main", "c1")
            .DetachedHead("c2")
            .ViewRepoAsync();
        var detached = detachedRepo.AllBranches.Single(b => b.IsDetached);

        Assert.IsFalse(BranchPushPullCommands.CanPublishBranch(detachedRepo, detached));
        Assert.AreEqual(
            "A detached HEAD is no branch to publish: create a branch at it first (b)",
            BranchPushPullCommands.WhyNoPushUnpublished(detachedRepo, detached)
        );

        var mergedRepo = await new RepoBuilder()
            .Commit("c3", "Merge branch 'feature' into main", "c2", "f1")
            .Commit("f1", "Work on feature", "c1")
            .Commit("c2", "Second", "c1")
            .Commit("c1", "Initial")
            .BranchWithRemote("main", "c3", isCurrent: true)
            .ViewRepoAsync();
        var feature = mergedRepo.AllBranches.Single(b => !b.IsGitBranch && b.NiceName == "feature");

        Assert.IsFalse(BranchPushPullCommands.CanPublishBranch(mergedRepo, feature));
        Assert.AreEqual(
            "'feature' was deleted: gmd knows it from a merge message",
            BranchPushPullCommands.WhyNoPushUnpublished(mergedRepo, feature)
        );
    }

    // 'Push all branches' takes one row per branch, i.e. a branch and its remote count once, and
    // it is the remote name that ends up being pushed
    [TestMethod]
    public async Task TestPushAllTakesTheBranchesThatAreAheadOnlyOnce()
    {
        var repo = await Mixed().ViewRepoAsync(ShowBranches.AllActive);

        CollectionAssert.AreEqual(
            new[] { "origin/dev", "origin/feat" },
            BranchPushPullCommands.BranchesToPush(repo).Select(b => b.Name).ToArray()
        );
    }

    // 'Pull all branches' takes the branches that are behind only. It leaves the current branch
    // out, which PullAllBranches has already pulled by then, and the diverged one, which a fetch
    // cannot fast-forward. 'old' being here is the point of the test: one diverged branch used to
    // fail the whole command, so every branch after it went unpulled.
    [TestMethod]
    public async Task TestPullAllTakesTheRemoteBranchesThatAreBehindExceptTheCurrent()
    {
        var repo = await Mixed().ViewRepoAsync(ShowBranches.AllActive);

        CollectionAssert.AreEqual(
            new[] { "origin/old" },
            BranchPushPullCommands.BranchesToPull(repo, "origin/main").Select(b => b.Name).ToArray()
        );
    }

    // The branches pull all has to leave alone, which it reports rather than passing over: a
    // diverged branch keeps its behind marker, so silence would look like the pull having failed
    [TestMethod]
    public async Task TestPullAllLeavesOutTheDivergedBranch()
    {
        var repo = await Mixed().ViewRepoAsync(ShowBranches.AllActive);

        CollectionAssert.AreEqual(
            new[] { "origin/div" },
            BranchPushPullCommands.DivergedBranchesToPull(repo, "origin/main").Select(b => b.Name).ToArray()
        );
    }

    // The branch menu's Push of a diverged branch that is not current, and 'p' with it highlighted,
    // ran a plain push, which git refused with its non-fast-forward error in a box
    [TestMethod]
    public async Task TestADivergedBranchNotCheckedOutIsNotPushed()
    {
        var repo = await Mixed().ViewRepoAsync(ShowBranches.AllActive);
        var branch = repo.BranchByName["origin/div"];

        Assert.IsFalse(BranchPushPullCommands.CanPushBranch(repo, branch));
        Assert.AreEqual(
            "'div' and origin's have both moved on: switch to it and pull first",
            BranchPushPullCommands.WhyNoPushBranch(repo, branch)
        );
    }

    // The current one can, through PushCurrentBranch, which asks whether to push it with force
    [TestMethod]
    public async Task TestTheCurrentBranchDivergedIsPushedAfterAsking()
    {
        var repo = await Diverged().ViewRepoAsync();

        Assert.IsTrue(BranchPushPullCommands.CanPushBranch(repo, repo.BranchByName["origin/main"]));
    }

    // A branch checked out in another worktree is left alone as well, and silently: git refuses
    // to move it from here, and that worktree will pull it itself
    [TestMethod]
    public async Task TestPullAllLeavesOutABranchCheckedOutInAnotherWorktree()
    {
        var repo = await Mixed().Worktree("/test/repo-old", "old").ViewRepoAsync(ShowBranches.AllActive);

        Assert.AreEqual(0, BranchPushPullCommands.BranchesToPull(repo, "origin/main").Count());
        CollectionAssert.AreEqual(
            new[] { "origin/div" },
            BranchPushPullCommands.DivergedBranchesToPull(repo, "origin/main").Select(b => b.Name).ToArray()
        );
    }

    // A branch that is not checked out and whose remote branch a force push rewrote is pulled by
    // taking the new version, which it can when it has no commits of its own to move onto it
    [TestMethod]
    public async Task TestARewrittenBranchNotCheckedOutIsPulledWhenItHasNoCommitsOfItsOwn()
    {
        var repo = await Rewritten(hasOwnCommit: false).ViewRepoAsync("div");

        Assert.IsTrue(BranchPushPullCommands.CanPullBranch(repo, repo.BranchByName["origin/div"]));
    }

    [TestMethod]
    public async Task TestARewrittenBranchNotCheckedOutWithCommitsOfItsOwnIsNot()
    {
        var repo = await Rewritten(hasOwnCommit: true).ViewRepoAsync("div");
        var branch = repo.BranchByName["origin/div"];

        Assert.IsFalse(BranchPushPullCommands.CanPullBranch(repo, branch));
        Assert.AreEqual(
            "'origin/div' was rewritten by a force push: switch to 'div', and pull moves your 1 commit onto it",
            BranchPushPullCommands.WhyNoPullBranch(repo, branch)
        );
    }

    // A force push that only dropped commits leaves the branch just ahead, with nothing new on origin,
    // and it is pulled all the same: by taking the new version, which leaves the dropped commits out.
    // Its push is a plain one, which git would take, and which put them back.
    [TestMethod]
    public async Task TestABranchAForcePushDroppedCommitsFromIsPulled()
    {
        var repo = await Dropped(isCurrent: true).ViewRepoAsync("div");

        Assert.IsTrue(BranchPushPullCommands.CanPullCurrentBranch(repo));
        Assert.IsTrue(BranchPushPullCommands.CanPull(repo));
        Assert.IsTrue(BranchPushPullCommands.CanPullBranch(repo, repo.BranchByName["origin/div"]));
        Assert.IsTrue(BranchPushPullCommands.CanPushCurrentBranch(repo));
        Assert.IsTrue(ForcePushes.IsPushedBack(repo.RemoteRewrites["div"]));
    }

    // One that is not checked out, with no commits of its own, is pulled by Pull All with the rest
    [TestMethod]
    public async Task TestPullAllPullsABranchAForcePushDroppedCommitsFrom()
    {
        var repo = await Dropped(isCurrent: false).ViewRepoAsync("div");

        Assert.IsTrue(BranchPushPullCommands.CanPullBranch(repo, repo.BranchByName["origin/div"]));
        CollectionAssert.AreEqual(
            new[] { "div" },
            BranchPushPullCommands.RewritesToPull(repo, "").Select(r => r.BranchName).ToArray()
        );
        Assert.AreEqual(0, BranchPushPullCommands.DivergedBranchesToPull(repo, "").Count());
    }

    // 'div' had v0 and v1 on origin; a force push took it back to c2, dropping both
    static RepoBuilder Dropped(bool isCurrent) =>
        new RepoBuilder()
            .Commit("v1", "Div two", "v0")
            .Commit("v0", "Div work", "c2")
            .Commit("c2", "Second", "c1")
            .Commit("c1", "Initial")
            .BranchWithRemote("main", "c2", isCurrent: !isCurrent)
            .BranchWithRemote("div", "v1", isCurrent: isCurrent, remoteTipCommit: "c2", ahead: 2)
            .RemoteReflog("origin/div", "c2", "fetch: forced-update")
            .RemoteReflog("origin/div", "v1", "update by push");

    // 'div' had v0 on origin, which a force push replaced with its copy v1, on b1
    static RepoBuilder Rewritten(bool hasOwnCommit)
    {
        var builder = new RepoBuilder();
        if (hasOwnCommit)
            builder.Commit("w1", "Own work", "v0");
        return builder
            .CopyOf("v1", "v0", "b1")
            .Commit("b1", "Moved on", "c2")
            .Commit("v0", "Div work", "c2")
            .Commit("c2", "Second", "c1")
            .Commit("c1", "Initial")
            .BranchWithRemote("main", "c2", isCurrent: true)
            .BranchWithRemote("div", hasOwnCommit ? "w1" : "v0", remoteTipCommit: "v1", ahead: 1, behind: 2)
            .RemoteReflog("origin/div", "v1", "fetch: forced-update")
            .RemoteReflog("origin/div", "v0", "update by push");
    }

    // The status is the callers' check, not the branch lists'
    [TestMethod]
    public async Task TestPushAllBranchListIgnoresUncommittedChanges()
    {
        var repo = await Ahead().WithStatus(modified: 1).ViewRepoAsync();

        CollectionAssert.AreEqual(
            new[] { "origin/main" },
            BranchPushPullCommands.BranchesToPush(repo).Select(b => b.Name).ToArray()
        );
    }

    static RepoBuilder Synced() =>
        new RepoBuilder()
            .Commit("c2", "Second", "c1")
            .Commit("c1", "Initial")
            .BranchWithRemote("main", "c2", isCurrent: true);

    static RepoBuilder Ahead() =>
        new RepoBuilder()
            .Commit("l1", "Local 1", "c1")
            .Commit("c1", "Initial")
            .BranchWithRemote("main", "l1", isCurrent: true, remoteTipCommit: "c1", ahead: 1);

    static RepoBuilder Behind() =>
        new RepoBuilder()
            .Commit("r1", "Remote 1", "c2")
            .Commit("c2", "Second", "c1")
            .Commit("c1", "Initial")
            .BranchWithRemote("main", "c2", isCurrent: true, remoteTipCommit: "r1", behind: 1);

    static RepoBuilder Diverged() =>
        new RepoBuilder()
            .Commit("l2", "Local 2", "l1")
            .Commit("l1", "Local 1", "c2")
            .Commit("r1", "Remote 1", "c2")
            .Commit("c2", "Second", "c1")
            .Commit("c1", "Initial")
            .BranchWithRemote("main", "l2", isCurrent: true, remoteTipCommit: "r1", ahead: 2, behind: 1);

    static RepoBuilder LocalOnly() =>
        new RepoBuilder()
            .Commit("c2", "Second", "c1")
            .Commit("c1", "Initial")
            .LocalBranch("main", "c2", isCurrent: true);

    // main is the current branch and behind, dev and feat are ahead, div is diverged and old is
    // behind without being current, i.e. one branch for each case push all and pull all have to
    // tell apart. 'old' is what tells "the diverged branch is skipped" apart from "nothing was
    // pulled at all".
    static RepoBuilder Mixed() =>
        new RepoBuilder()
            .Commit("o1", "Old remote", "c2")
            .Commit("v2", "Div local", "c2")
            .Commit("v1", "Div remote", "c2")
            .Commit("f1", "Feat work", "c2")
            .Commit("d1", "Dev work", "c2")
            .Commit("r1", "Remote 1", "c2")
            .Commit("c2", "Second", "c1")
            .Commit("c1", "Initial")
            .BranchWithRemote("main", "c2", isCurrent: true, remoteTipCommit: "r1", behind: 1)
            .BranchWithRemote("dev", "d1", remoteTipCommit: "c2", ahead: 1)
            .BranchWithRemote("feat", "f1", remoteTipCommit: "c2", ahead: 1)
            .BranchWithRemote("div", "v2", remoteTipCommit: "v1", ahead: 1, behind: 1)
            .BranchWithRemote("old", "c2", remoteTipCommit: "o1", behind: 1);
}
