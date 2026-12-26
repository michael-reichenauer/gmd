using gmd.Git;
using gmd.Git.Private;
using gmdTest.Utils;

namespace gmdTest.Git;

[TestClass]
public class ReflogServiceTest
{
    const string A = "a000000000000000000000000000000000000000";
    const string B = "b000000000000000000000000000000000000000";

    // Output of: git reflog show --exclude=refs/* --all --glob=refs/heads/* --format=%H%x00%gD%x00%gs
    //
    // Each ref's entries are listed latest first (git interleaves the refs, by time), and every other
    // worktree's HEAD has a reflog of its own. Assembled rather than pasted, for the NULs.
    static readonly string Output = string.Join(
        "\n",
        [
            $"{B}\0refs/heads/feature@{{0}}\0commit: Feature work",
            $"{A}\0refs/heads/feature@{{1}}\0branch: Created from HEAD",
            $"{A}\0refs/heads/main@{{0}}\0commit (initial): Initial",
            $"{B}\0HEAD@{{0}}\0commit: Feature work",
            $"{A}\0HEAD@{{1}}\0checkout: moving from main to feature",
            $"{A}\0HEAD@{{2}}\0commit (initial): Initial",
            $"{A}\0worktrees/topic/HEAD@{{0}}\0",
        ]
    );

    [TestMethod]
    public async Task TestReflogEntriesAreParsed()
    {
        var cmd = new FakeCmd(Output);
        var entries = AssertOk(await new ReflogService(cmd).GetReflogAsync("/wd"));

        Assert.AreEqual(
            "reflog show --exclude=refs/* --all --glob=refs/heads/* --no-show-signature --format=%H%x00%gD%x00%gs",
            cmd.Calls[0].Args
        );
        CollectionAssert.AreEqual(
            new[]
            {
                new ReflogEntry(B, "refs/heads/feature", 0, "commit: Feature work"),
                new ReflogEntry(A, "refs/heads/feature", 1, "branch: Created from HEAD"),
                new ReflogEntry(A, "refs/heads/main", 0, "commit (initial): Initial"),
                new ReflogEntry(B, "HEAD", 0, "commit: Feature work"),
                new ReflogEntry(A, "HEAD", 1, "checkout: moving from main to feature"),
                new ReflogEntry(A, "HEAD", 2, "commit (initial): Initial"),
                new ReflogEntry(A, "worktrees/topic/HEAD", 0, ""),
            },
            entries.ToArray()
        );
    }

    // An older git, 2.43 for one, lists the HEAD of the worktree it runs in twice, as 'HEAD' and as
    // the other worktrees name it, 'main-worktree/HEAD' in the main one. It is read once.
    [TestMethod]
    public async Task TestTheWorktreesOwnHeadListedTwiceIsReadOnce()
    {
        var output = string.Join(
            "\n",
            [
                $"{A}\0HEAD@{{0}}\0commit (initial): Initial",
                $"{A}\0main-worktree/HEAD@{{0}}\0commit (initial): Initial",
                $"{A}\0worktrees/topic/HEAD@{{0}}\0",
                $"{A}\0refs/heads/main@{{0}}\0commit (initial): Initial",
            ]
        );

        var entries = AssertOk(await new ReflogService(new FakeCmd(output)).GetReflogAsync("/wd"));

        CollectionAssert.AreEqual(
            new[] { "HEAD", "worktrees/topic/HEAD", "refs/heads/main" },
            entries.Select(e => e.Ref).ToArray()
        );
    }

    // A ref name can hold '@' ('feature@2') and a message can hold anything but a newline, so the
    // selector is split at its last '@{' and the fields at the NULs
    [TestMethod]
    public void TestNamesAndMessagesWithSpecialCharacters()
    {
        var entries = ReflogService
            .Parse($"{A}\0refs/heads/feature@2@{{3}}\0commit: Fix @{{0}} and a \"quote\"")
            .ToList();

        Assert.AreEqual(new ReflogEntry(A, "refs/heads/feature@2", 3, "commit: Fix @{0} and a \"quote\""), entries[0]);
    }

    [TestMethod]
    public void TestAnEmptyOrMalformedReflogGivesNoEntries()
    {
        Assert.AreEqual(0, ReflogService.Parse("").Count());
        Assert.AreEqual(0, ReflogService.Parse($"{A}\0refs/heads/main\0commit: no index").Count());
        Assert.AreEqual(0, ReflogService.Parse("not a reflog line").Count());
    }

    // The reflogs of given refs only, e.g. of the remote branches that have diverged
    [TestMethod]
    public async Task TestReflogsOfGivenRefs()
    {
        var cmd = new FakeCmd($"{A}\0refs/remotes/origin/dev@{{0}}\0fetch: forced-update\n");

        var entries = AssertOk(
            await new ReflogService(cmd).GetRefReflogsAsync(["refs/remotes/origin/dev", "refs/remotes/origin/x"], "/wd")
        );

        Assert.AreEqual(
            "reflog show --no-show-signature --format=%H%x00%gD%x00%gs refs/remotes/origin/dev refs/remotes/origin/x",
            cmd.Calls[0].Args
        );
        Assert.AreEqual(new ReflogEntry(A, "refs/remotes/origin/dev", 0, "fetch: forced-update"), entries[0]);
    }

    [TestMethod]
    public async Task TestNoReflogsOfNoRefs()
    {
        var cmd = new FakeCmd("");

        Assert.AreEqual(0, AssertOk(await new ReflogService(cmd).GetRefReflogsAsync([], "/wd")).Count);
        Assert.AreEqual(0, cmd.Calls.Count);
    }
}
