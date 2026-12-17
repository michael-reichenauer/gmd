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

    // gmd's own merges list what the branch changes, and git's 'merge --log' the commits merged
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
        Assert.AreEqual("A paragraph of two lines", Description("Merge\n\nA paragraph\nof two lines\n\nAnother"));
    }

    [TestMethod]
    public void TestTrailersAreNoDescription()
    {
        Assert.AreEqual("", Description("Merge branch 'dev'"));
        Assert.AreEqual("", Description("Merge branch 'dev'\n\nCo-Authored-By: A <a@b.c>\nClaude-Session: x"));
        Assert.AreEqual("Text", Description("Merge branch 'dev'\n\nText\nCo-Authored-By: A <a@b.c>"));
    }

    // A release's merge has the release notes, which start with a heading
    [TestMethod]
    public void TestAHeadingIsPassedOver()
    {
        Assert.AreEqual("The first", Description("Merge branch 'dev' for v1.2\n\n### New\n\n- The first\n- More"));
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
            Message = message,
            ParentIds = isMerge ? [RepoBuilder.Sha("a1"), RepoBuilder.Sha("a2")] : [],
        };
    }
}
