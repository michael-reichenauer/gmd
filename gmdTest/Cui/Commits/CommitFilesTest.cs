using gmd.Cui.Commits;
using gmd.Cui.Common.Domain;
using gmd.Server;

namespace gmdTest.Cui.Commits;

// The commit dialog's checklist: every changed file ticked at first, which commits everything as a
// commit always did, and the paths of what is left ticked once some are unticked
[TestClass]
public class CommitFilesTest
{
    [TestMethod]
    public void TestEveryFileIsTickedAtFirstAndThatIsAllOfIt()
    {
        var files = new CommitFiles(Status(modified: ["b.txt"], added: ["a.txt"], deleted: ["c.txt"]));

        Assert.AreEqual("A a.txt, M b.txt, D c.txt", string.Join(", ", files.Files.Select(f => $"{f.Kind} {f.Path}")));
        Assert.AreEqual(3, files.TickedCount);
        Assert.IsNull(files.PathsToCommit, "All of it, committed as a commit always was");
    }

    [TestMethod]
    public void TestTheTickedPathsAreCommitted()
    {
        var files = new CommitFiles(Status(modified: ["b.txt"], added: ["a.txt"], deleted: ["c.txt"]));

        files.Toggle(1);

        Assert.AreEqual(2, files.TickedCount);
        CollectionAssert.AreEqual(new[] { "a.txt", "c.txt" }, files.PathsToCommit!.ToArray());
    }

    // How many lines of a ticked file are left out with x in the diff, read as asked, since the diff
    // can be opened from the dialog and change them; and the ticked files with some, which amending an
    // older commit refuses
    [TestMethod]
    public void TestTheLinesLeftOutOfAFileAreCounted()
    {
        var leftOut = new LeftOutLines();
        var files = new CommitFiles(Status(modified: ["a.txt", "b.txt"]), leftOut: leftOut);

        leftOut.LeaveOut("b.txt", [new(true, 1, "x"), new(false, 1, "y")]);

        Assert.AreEqual("0, 2", $"{files.LeftOutCount(0)}, {files.LeftOutCount(1)}");
        Assert.AreEqual("b.txt", string.Join(", ", files.TickedWithLinesLeftOut.Select(f => f.Path)));
        files.Toggle(1);
        Assert.AreEqual(0, files.TickedWithLinesLeftOut.Count, "Unticked, the file is left out whole");
    }

    // A rename is one file to tick, and both its paths to commit: the one goes, the other comes
    [TestMethod]
    public void TestARenameCommitsBothItsPaths()
    {
        var files = new CommitFiles(Status(modified: ["z.txt"], renamedFrom: ["old.txt"], renamedTo: ["new.txt"]));

        Assert.AreEqual("R old.txt → new.txt", $"{files.Files[0].Kind} {files.Files[0].Path}");
        files.Toggle(1);
        CollectionAssert.AreEqual(new[] { "old.txt", "new.txt" }, files.PathsToCommit!.ToArray());
    }

    // 'a' ticks all, or unticks all once all are ticked
    [TestMethod]
    public void TestToggleAllTicksAllOrNone()
    {
        var files = new CommitFiles(Status(modified: ["a.txt", "b.txt"]));

        files.ToggleAll();
        Assert.AreEqual(0, files.TickedCount);
        CollectionAssert.AreEqual(Array.Empty<string>(), files.PathsToCommit!.ToArray());

        files.Toggle(0);
        files.ToggleAll();
        Assert.AreEqual(2, files.TickedCount);
        Assert.IsNull(files.PathsToCommit);
    }

    // The amend of an older commit starts with none ticked, since that is most often a new message,
    // and its paths are the ticked ones, none for a new message alone
    [TestMethod]
    public void TestForAnOlderCommitNoneIsTickedAtFirst()
    {
        var files = new CommitFiles(Status(modified: ["a.txt", "b.txt"]), isTicked: false);

        Assert.AreEqual(0, files.TickedCount);
        CollectionAssert.AreEqual(Array.Empty<string>(), files.TickedPaths.ToArray());

        files.Toggle(1);
        CollectionAssert.AreEqual(new[] { "b.txt" }, files.TickedPaths.ToArray());
    }

    static Status Status(
        string[]? modified = null,
        string[]? added = null,
        string[]? deleted = null,
        string[]? renamedFrom = null,
        string[]? renamedTo = null
    ) =>
        new(
            modified?.Length ?? 0,
            added?.Length ?? 0,
            deleted?.Length ?? 0,
            0,
            renamedFrom?.Length ?? 0,
            GitOperation.None,
            "",
            "",
            "",
            0,
            0,
            true,
            modified ?? [],
            added ?? [],
            deleted ?? [],
            [],
            renamedFrom ?? [],
            renamedTo ?? []
        );
}
