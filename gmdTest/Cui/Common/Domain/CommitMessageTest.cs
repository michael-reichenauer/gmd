using gmd.Cui.Common.Domain;
using gmdTest.Fixtures;

namespace gmdTest.Cui.Common.Domain;

[TestClass]
public class CommitMessageTest
{
    [TestMethod]
    public void TestAMergeIsDescribedByTheFirstLineBelowItsSubject()
    {
        Assert.AreEqual("What it is of", Description("Merge branch 'dev'\n\nWhat it is of\n\nAnd more"));
    }

    // gmd's own merges list what the branch changes, some right below the subject
    [TestMethod]
    public void TestAListsMarkIsLeftOutAndTheItemEndsAtTheNext()
    {
        Assert.AreEqual("The first", Description("Merge branch 'dev'\n\n- The first\n- The second"));
        Assert.AreEqual("The first", Description("Merge branch 'dev'\n* The first\n* The second"));
    }

    [TestMethod]
    public void TestAWrappedLineIsJoined()
    {
        Assert.AreEqual(
            "The first, which goes on",
            Description("Merge branch 'dev'\n\n- The first,\n  which goes on\n- The second")
        );
        Assert.AreEqual(
            "A paragraph of two lines",
            Description("Merge branch 'dev'\n\nA paragraph\nof two lines\n\nAnother")
        );
    }

    [TestMethod]
    public void TestTrailersAreNoDescription()
    {
        Assert.AreEqual("", Description("Merge branch 'dev'"));
        Assert.AreEqual("", Description("Merge branch 'dev'\n\nCo-Authored-By: A <a@b.c>\nClaude-Session: x"));
        Assert.AreEqual("Text", Description("Merge branch 'dev'\n\nText\nCo-Authored-By: A <a@b.c>"));
    }

    // 'git merge --log' lists the subjects of the commits merged below a line naming the branch
    [TestMethod]
    public void TestTheFirstCommitOfAMergeLogIsTaken()
    {
        Assert.AreEqual(
            "Add login",
            Description("Merge branch 'topic'\n\n* topic:\n  Add login\n  Fix cart total\n  Bump version")
        );
    }

    // The files that conflicted, which git leaves in the message of a merge committed with no
    // editor, as comments, and an older git with no '#', say nothing of what the merge is of
    [TestMethod]
    public void TestTheConflictedFilesAreNoDescription()
    {
        Assert.AreEqual("", Description("Merge branch 'dev'\n\n# Conflicts:\n#\tsrc/app.js"));
        Assert.AreEqual("", Description("Merge branch 'dev'\n\nConflicts:\n\tsrc/app.js"));
        Assert.AreEqual("Text", Description("Merge branch 'dev'\n\nText\n\n# Conflicts:\n#\tsrc/app.js"));
    }

    // A subject wrapped over two lines is not its own description
    [TestMethod]
    public void TestASubjectThatGoesOnIsPassedOver()
    {
        Assert.AreEqual("", Description("Merge remote-tracking branch 'origin/feature/x'\ninto release/2.0"));
        Assert.AreEqual("Text", Description("Merge remote-tracking branch 'origin/x'\ninto release/2.0\n\nText"));
    }

    [TestMethod]
    public void TestATrailerNotKnownByNameIsNoDescriptionEither()
    {
        Assert.AreEqual("", Description("Merged in feature/x (pull request #12)\n\nApproved-by: Anna Berg"));
        Assert.AreEqual("", Description("Merge branch 'x' into 'main'\n\nSee merge request group/repo!12"));
        Assert.AreEqual("Note: it is text", Description("Merge branch 'dev'\n\nNote: it is text"));
    }

    [TestMethod]
    public void TestTabsAndRunsOfSpacesBecomeOneSpace()
    {
        Assert.AreEqual("One two three", Description("Merge branch 'dev'\n\nOne\ttwo   three"));
    }

    // A release's merge has the release notes, which start with a heading
    [TestMethod]
    public void TestAHeadingIsPassedOver()
    {
        Assert.AreEqual("The first", Description("Merge branch 'dev' for v1.2\n\n### New\n\n- The first\n- More"));
    }

    // Only a subject that names the branch merged and no more is replaced: one written by hand says
    // what the merge is of itself
    [TestMethod]
    public void TestAMergeWithASubjectOfItsOwnHasNoDescription()
    {
        Assert.AreEqual("", Description("Bring the new parser into main\n\nIt replaces the old one"));
        Assert.AreEqual("", Description("Release 2.0\n\n- The first"));
        Assert.AreEqual("", Description("Merged PR 12: The new parser\n\nIt replaces the old one"));
    }

    [TestMethod]
    public void TestTheSubjectsGitAndTheHostingServicesWriteAreReplaced()
    {
        string[] subjects =
        [
            "Merge branch 'dev'",
            "Merge branch 'dev' into main",
            "Merge branch 'dev' into main (#12)",
            "Merge branch 'dev' for v1.2",
            "Merge branches 'a' and 'b'",
            "Merge remote-tracking branch 'origin/dev' into main",
            "Merge pull request #12 from anna/dev",
            "Merge tag 'v1.0' into dev",
            "Merge commit '1a2b3c4' into dev",
            "Merge dev into main",
            "Merged in feature/x (pull request #12)",
        ];
        foreach (var subject in subjects)
            Assert.AreEqual("Text", Description(subject + "\n\nText"), subject);
    }

    [TestMethod]
    public void TestACommitThatIsNoMergeHasNoDescription()
    {
        Assert.AreEqual("", CommitMessage.MergeDescription(Commit("Subject\n\nMore about it", isMerge: false)));
    }

    static string Description(string message) => CommitMessage.MergeDescription(Commit(message, isMerge: true));

    static gmd.Server.Commit Commit(string message, bool isMerge)
    {
        var commit = new RepoBuilder()
            .Commit("c1", "x")
            .BranchWithRemote("main", "c1", isCurrent: true)
            .ViewRepoAsync()
            .Result.ViewCommits[0];
        return commit with
        {
            Subject = message.Split('\n')[0],
            Message = message,
            ParentIds = isMerge ? [RepoBuilder.Sha("a1"), RepoBuilder.Sha("a2")] : [],
        };
    }
}
