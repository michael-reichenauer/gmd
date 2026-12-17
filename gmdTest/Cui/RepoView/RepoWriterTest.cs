using gmd.Common;
using gmd.Cui.Common.Content;
using gmd.Cui.Common.Domain;
using gmd.Cui.Common.Drawing;
using gmd.Cui.Graphs;
using gmd.Cui.RepoView;
using gmd.Cui.RepoView.Model;
using gmd.Server;
using gmdTest.Fixtures;

namespace gmdTest.Cui.RepoView;

// One row of the log view: the graph, the stash and current and ahead/behind markers, then the
// subject with its branch tips and tags, and finally the sid, author and time columns that are
// dropped as the view narrows. RepoWriter names no Terminal.Gui type and reads only the shown repo
// and its graph, so a page of rows can be drawn and asserted as a picture.
//
// The widths below are measured against Fixture(), not calculated: the arm is chosen by
// commitWidth = width + 1 - (graphWidth + 3), so the same pane sits in different arms for
// different repos, and showing a branch can push a row down an arm by widening the graph.
[TestClass]
public class RepoWriterTest
{
    // The fixture's graph is 4 columns wide, which is what puts the arm boundaries at the widths
    // used below. Asserted so that a change to the fixture fails here rather than quietly moving
    // every width test into a neighbouring arm.
    [TestMethod]
    public async Task TestTheFixtureGraphIsFourColumnsWide()
    {
        Assert.AreEqual(4, (await View()).Graph.Width);
    }

    [TestMethod]
    public async Task TestAFullWidthRowHasEveryColumn()
    {
        Assert.AreEqual(
            """
            ┣┬┺ ● Merge branch 'dev' into main                                  (^)(● main) c3000000 Test Author    2024-10-15 12:00
            ┣     Second                                                                    c2000000 Test Author    2024-10-15 11:58
            ┗╯    Initial                                                                   c1000000 Test Author    2024-10-15 11:57
            """,
            Page(await View(), 120)
        );
    }

    // The four arms of ColumnWidths, at the width each one starts and ends at

    [TestMethod]
    public async Task TestTheWidestArmKeepsTheSidAndTheFullAuthorAndTime()
    {
        StringAssert.EndsWith(FirstRow(await View(), 116), "c3000000 Test Author    2024-10-15 12:00");
    }

    [TestMethod]
    public async Task TestOneColumnNarrowerCutsTheAuthorAndTheTime()
    {
        StringAssert.EndsWith(FirstRow(await View(), 115), "c3000000 Test Auth 2024-10-15");
        StringAssert.EndsWith(FirstRow(await View(), 106), "c3000000 Test Auth 2024-10-15", "Still the same arm");
    }

    [TestMethod]
    public async Task TestNarrowerStillDropsTheSid()
    {
        StringAssert.EndsWith(FirstRow(await View(), 105), "Test Auth 2024-10-15");
        StringAssert.EndsWith(FirstRow(await View(), 76), "Test Auth 2024-10-15", "Still the same arm");
    }

    [TestMethod]
    public async Task TestTheNarrowestArmDropsTheSidAuthorAndTime()
    {
        Assert.AreEqual(
            "┣┬┺ ● Merge branch 'dev' into main                              (^)(● main)",
            FirstRow(await View(), 75)
        );
    }

    // The subject marks what it cut with the '┅' that the rest of the UI and gmd/doc/help.md use
    [TestMethod]
    public async Task TestALongSubjectIsCutWithAnEllipsis()
    {
        var repo = await new RepoBuilder()
            .Commit("c1", new string('x', 200))
            .BranchWithRemote("main", "c1", isCurrent: true)
            .ViewRepoAsync();

        StringAssert.Contains(FirstRow(new FakeRepoSnapshot(repo), 120), "x┅(^)(● main)");
    }

    // A merge's subject only names the branch merged, which the graph shows, so its row says the
    // first line of its message below the subject instead, after a mark, with a list's '- ' and
    // the trailers left out
    [TestMethod]
    public async Task TestAMergeShowsTheFirstLineBelowItsSubject()
    {
        Assert.AreEqual(
            """
            ┣┬┺ ● ⇠ The log shows what a merge is of                            (^)(● main) c3000000 Test Author    2024-10-15 12:00
            ┣     Second                                                                    c2000000 Test Author    2024-10-15 11:58
            ┗╯    Initial                                                                   c1000000 Test Author    2024-10-15 11:57
            """,
            Page(await DescribedMerge(), 120)
        );
    }

    // The mark is dim, and the description in the color the subject would have
    [TestMethod]
    public async Task TestAMergeDescriptionHasTheColorOfTheSubject()
    {
        var row = Rows(await DescribedMerge(), 120, currentIndex: 1)[0]; // The cursor's row has its own colors

        StringAssert.Contains(TextColors.Of(row), " D WWW WWW WWWWW ");
    }

    // Turned off, with l or in the Config dialog, a merge shows its subject as every other row
    [TestMethod]
    public async Task TestAMergeShowsItsSubjectWhenDescriptionsAreTurnedOff()
    {
        var config = new Config { ShowMergeDescriptions = false };

        var row = Rows(await DescribedMerge(), 120, config: config)[0].ToString();

        StringAssert.Contains(row, "● Merge branch 'dev' into main ");
    }

    // A commit that is no merge shows its subject whatever is below it
    [TestMethod]
    public async Task TestOnlyAMergeShowsItsDescription()
    {
        var repo = await new RepoBuilder()
            .Commit("c1", "Subject\n\nMore about it")
            .BranchWithRemote("main", "c1", isCurrent: true)
            .ViewRepoAsync();

        StringAssert.Contains(FirstRow(new FakeRepoSnapshot(repo), 120), "● Subject ");
    }

    static async Task<FakeRepoSnapshot> DescribedMerge() =>
        new FakeRepoSnapshot(
            await new RepoBuilder()
                .Commit(
                    "c3",
                    "Merge branch 'dev' into main\n\n- The log shows what a merge is of\n- And more\n\nCo-Authored-By: A <a@b.c>",
                    "c2",
                    "d1"
                )
                .Commit("d1", "Work on dev", "c1")
                .Commit("c2", "Second", "c1")
                .Commit("c1", "Initial")
                .BranchWithRemote("main", "c3", isCurrent: true)
                .LocalBranch("dev", "d1")
                .ViewRepoAsync()
        );

    // A subject too long for the column is cut to leave the tips and tags up to 20 columns, half
    // each when both need more. It left them 6, as it took their widths before they were set, so at
    // 80 columns the branch and its tag read '(^┅[r┅'.
    [TestMethod]
    public async Task TestALongSubjectLeavesRoomForTheTipsAndTags()
    {
        var repo = await new RepoBuilder()
            .Commit("c1", new string('x', 200))
            .BranchWithRemote("main", "c1")
            .BranchWithRemote("feature/a-long-branch-name", "c1", isCurrent: true)
            .Tag("release-2024-10-15", "c1")
            .ViewRepoAsync();

        StringAssert.Contains(FirstRow(new FakeRepoSnapshot(repo), 80), "x┅(^)(main)┅[release-┅");
    }

    // Characterization, and a wart: the sid, author and time columns are cut by Txt
    // (RepoWriter.cs:328) with a plain text[..width] and no '┅', so a shortened time reads as if it
    // were meant to be a date and a shortened author as if that were their name. Pinned rather
    // than changed — the marker would cost a column the arm has already run out of.
    [TestMethod]
    public async Task TestACutAuthorAndTimeAreNotMarkedAsCut()
    {
        var row = FirstRow(await View(), 115);

        StringAssert.EndsWith(row, "Test Auth 2024-10-15");
        Assert.IsFalse(row.EndsWith('┅'), "The time is cut to look like a date, with nothing saying so");
    }

    // Which rows are drawn, i.e. the window the view asks for

    [TestMethod]
    public async Task TestOnlyTheAskedForRowsAreDrawn()
    {
        Assert.AreEqual(
            """
            ┣     Second                                                                    c2000000 Test Author    2024-10-15 11:58
            ┗╯    Initial                                                                   c1000000 Test Author    2024-10-15 11:57
            """,
            Page(await View(), 120, firstRow: 1, count: 2)
        );
    }

    [TestMethod]
    public async Task TestACountBeyondTheEndIsClamped()
    {
        Assert.AreEqual(3, Rows(await View(), 120, count: 99).Count);
    }

    // The view can ask for a row a refresh has since removed, so this must clamp rather than
    // throw — it is read straight out of ViewCommits
    [TestMethod]
    public async Task TestACurrentIndexBeyondTheEndIsClamped()
    {
        Assert.AreEqual(3, Rows(await View(), 120, currentIndex: 99).Count);
        Assert.AreEqual(3, Rows(await View(), 120, currentIndex: -5).Count);
    }

    [TestMethod]
    public async Task TestNothingIsDrawnForACountOfZero()
    {
        Assert.AreEqual(0, Rows(await View(), 120, count: 0).Count);
    }

    [TestMethod]
    public void TestNothingIsDrawnForARepoWithNoCommitsInView()
    {
        Assert.AreEqual(0, Rows(new FakeRepoSnapshot(Repo.Empty), 120).Count);
    }

    // The markers between the graph and the subject

    [TestMethod]
    public async Task TestTheCurrentCommitIsMarked()
    {
        StringAssert.Contains(FirstRow(await View(), 120), "┺ ● Merge branch");
    }

    [TestMethod]
    public async Task TestADetachedHeadIsMarkedWithAStarRatherThanADot()
    {
        var rows = Page(await Detached(), 120).Split('\n');

        StringAssert.Contains(rows[1], "┺ * Initial");
        StringAssert.Contains(rows[1], "(● DETACHED)");
    }

    [TestMethod]
    public async Task TestAheadAndBehindCommitsAreMarkedAndColored()
    {
        // Hoovering a branch turns the current row's highlight off, which would otherwise give the
        // top row a background and color its spaces along with its text
        var rows = Rows(await Diverged(), 120, hooverBranch: "main", hooverIndex: 0);

        StringAssert.Contains(rows[0].ToString(), "▼Remote work");
        StringAssert.Contains(rows[1].ToString(), "▲Local work");

        // The subject takes the color of its marker: bright blue behind, bright green ahead
        StringAssert.Contains(TextColors.Of(rows[0]), "bbbbbbb bbbb");
        StringAssert.Contains(TextColors.Of(rows[1]), "gggggg gggg");
    }

    [TestMethod]
    public async Task TestTheUncommittedRowIsMarkedAndColored()
    {
        var repo = await Fixture().WithStatus(modified: 2).ViewRepoAsync();
        var row = Rows(new FakeRepoSnapshot(repo), 120)[0];

        StringAssert.Contains(row.ToString(), "©2 uncommitted changes");
        StringAssert.Contains(TextColors.Of(row), "yyyyyyyy", "Bright yellow while there is nothing conflicted");
    }

    [TestMethod]
    public async Task TestAConflictedUncommittedRowIsBrightRed()
    {
        var repo = await Fixture().WithStatus(modified: 2, conflicted: 1).ViewRepoAsync();
        var row = Rows(new FakeRepoSnapshot(repo), 120)[0];

        StringAssert.Contains(row.ToString(), "CONFLICTS: 1, 3 uncommitted changes");
        StringAssert.Contains(TextColors.Of(row), "rrrrrrrr");
    }

    [TestMethod]
    public async Task TestACommitWithAStashIsMarked()
    {
        var repo = await new RepoBuilder()
            .Commit("c2", "Second", "c1")
            .Commit("c1", "Initial")
            .BranchWithRemote("main", "c2", isCurrent: true)
            .Stash("stash@{0}", "c2")
            .ViewRepoAsync();

        StringAssert.Contains(FirstRow(new FakeRepoSnapshot(repo), 120), "┺ß● Second");
    }

    // The commit marked for a diff, in the stash's column, so that it is seen at the start of its
    // row, where Diff with in the menu of another commit only names it
    [TestMethod]
    public async Task TestTheCommitMarkedForADiffIsMarked()
    {
        var view = await View();
        var mark = new DiffMark();
        mark.Set(view.Path, RepoBuilder.Sha("c2"));

        // Hoovering a branch turns the current row's highlight off, see the ahead and behind test
        var rows = Rows(view, 120, hooverBranch: "main", hooverIndex: 0, diffMark: mark);

        StringAssert.StartsWith(rows[1].ToString(), "┣  ±  Second");
        StringAssert.StartsWith(TextColors.Of(rows[1]), "M  ±..WWWWWW", "Solid bright cyan, as no other mark is");
        Assert.IsFalse(rows[0].ToString().Contains('±') || rows[2].ToString().Contains('±'), "The one marked only");
    }

    // Its row is drawn on a background of its own from the mark to the end, the graph left as it is,
    // so that it is found again among the others when another is to be diffed with it, and is not
    // taken for the cursor's row. The author and time, dark on the other rows, are white on it.
    [TestMethod]
    public async Task TestTheRowMarkedForADiffHasABackgroundFromItsMarkOn()
    {
        var view = await View();
        var mark = new DiffMark();
        mark.Set(view.Path, RepoBuilder.Sha("c2"));

        var rows = Rows(view, 120, hooverBranch: "main", hooverIndex: 0, diffMark: mark);

        var row = rows[1];
        Assert.AreEqual(ColorName.Background, row.Fragments[0].Color.Background, "Not on the graph");
        Assert.AreEqual(Color.DiffMark, row.Fragments.First(f => f.Text == DiffMark.Marker).Color, "The mark its own");
        Assert.IsTrue(
            row.Fragments.SkipWhile(f => f.Text != DiffMark.Marker).Skip(1).All(IsMarkBg),
            "Every column after it"
        );
        Assert.AreEqual(Color.White.Foreground, row.Fragments[^1].Color.Foreground, "The author and time");
        Assert.IsFalse(rows[0].Fragments.Any(IsMarkBg) || rows[2].Fragments.Any(IsMarkBg), "The one marked only");
    }

    // The cursor's highlight replaces the background on its row, but not the mark itself, so that
    // marking a commit, which the cursor is on, is seen at once
    [TestMethod]
    public async Task TestTheCursorOnTheMarkedRowLeavesTheMarkAsItIs()
    {
        var view = await View();
        var mark = new DiffMark();
        mark.Set(view.Path, RepoBuilder.Sha("c2"));

        var row = Rows(view, 120, currentIndex: 1, diffMark: mark)[1];

        Assert.IsTrue(IsHighlighted(row));
        Assert.AreEqual(Color.DiffMark, row.Fragments.First(f => f.Text == DiffMark.Marker).Color);
        Assert.IsFalse(row.Fragments.Any(IsMarkBg), "The cursor's background throughout");
    }

    // A selection replaces it too, on the columns a selection covers, the subject on
    [TestMethod]
    public async Task TestTheMarkedRowSelectedIsDrawnAsSelected()
    {
        var view = await View();
        var mark = new DiffMark();
        mark.Set(view.Path, RepoBuilder.Sha("c2"));

        var row = Rows(view, 120, selection: new Selection(0, 0, 0, 1, 0), diffMark: mark)[1];

        Assert.IsTrue(IsSelected(row));
        Assert.AreEqual(Color.White.Foreground, row.Fragments[^1].Color.Background, "The time column it ends with");
    }

    // The mark is there for a moment and has to be seen, so it is drawn over a stash's 'ß', which
    // the top bar still counts
    [TestMethod]
    public async Task TestTheDiffMarkTakesTheColumnOverFromAStash()
    {
        var repo = await new RepoBuilder()
            .Commit("c2", "Second", "c1")
            .Commit("c1", "Initial")
            .BranchWithRemote("main", "c2", isCurrent: true)
            .Stash("stash@{0}", "c2")
            .ViewRepoAsync();
        var mark = new DiffMark();
        mark.Set(repo.Path, RepoBuilder.Sha("c2"));

        StringAssert.StartsWith(Rows(new FakeRepoSnapshot(repo), 120, diffMark: mark)[0].ToString(), "┣─┺±● Second");
    }

    // A mark is of the repository it was made in, so another one opened in the same gmd has none
    [TestMethod]
    public async Task TestAMarkInAnotherRepositoryIsNotDrawn()
    {
        var mark = new DiffMark();
        mark.Set("/some/other/repo", RepoBuilder.Sha("c2"));

        Assert.IsFalse(Page(await View(), 120, diffMark: mark).Contains('±'));
    }

    // The branch tips, i.e. the '(name)' after the subject saying which branches end at this commit

    [TestMethod]
    public async Task TestALocalAndRemoteBranchOnTheSameCommitAreCombined()
    {
        StringAssert.Contains(FirstRow(await View(), 120), "(^)(● main)");
    }

    // Diverged, so each names itself: '^' for the remote, the current marker for the local
    [TestMethod]
    public async Task TestADivergedLocalAndRemoteEachNameThemselves()
    {
        var rows = Page(await Diverged(), 120).Split('\n');

        StringAssert.Contains(rows[0], "(^/main)");
        StringAssert.Contains(rows[1], "(● main)");
    }

    [TestMethod]
    public async Task TestALocalOnlyBranchNamesItselfAlone()
    {
        var repo = await new RepoBuilder()
            .Commit("d1", "Work", "c1")
            .Commit("c1", "Initial")
            .LocalBranch("main", "c1", isCurrent: true)
            .LocalBranch("dev", "d1")
            .ViewRepoAsync();

        StringAssert.Contains(FirstRow(new FakeRepoSnapshot(repo), 120), "(● main)");
    }

    // A branch checked out in another worktree is marked with the folder glyph where the current
    // one has its dot, whether it names itself alone or together with its remote
    [TestMethod]
    public async Task TestABranchInAnotherWorktreeIsMarkedWithTheWorktreeGlyph()
    {
        var repo = await new RepoBuilder()
            .Commit("f1", "Feature", "c1")
            .Commit("d1", "Work", "c1")
            .Commit("c1", "Initial")
            .LocalBranch("main", "c1", isCurrent: true)
            .BranchWithRemote("dev", "d1")
            .LocalBranch("feat", "f1")
            .Worktree("/test/repo-dev", "dev")
            .Worktree("/test/repo-feat", "feat")
            .ViewRepoAsync(ShowBranches.AllActive);

        var page = Page(new FakeRepoSnapshot(repo), 120);

        StringAssert.Contains(page, "(⌂ feat)");
        StringAssert.Contains(page, "(^)(⌂ dev)");
        StringAssert.Contains(page, "(● main)");

        // And in the margin, where the current commit has its dot
        StringAssert.Contains(page, "⌂ Feature");
        StringAssert.Contains(page, "⌂ Work");
        StringAssert.Contains(page, "● Initial");
    }

    // The margin says what is checked out: here, or in another worktree, or neither
    [TestMethod]
    public async Task TestTheMarginMarksTheCommitCheckedOutInAnotherWorktree()
    {
        var repo = await new RepoBuilder()
            .Commit("d1", "Work", "c2")
            .Commit("c2", "Second", "c1")
            .Commit("c1", "Initial")
            .LocalBranch("main", "c2", isCurrent: true)
            .LocalBranch("dev", "d1")
            .Worktree("/test/repo-dev", "dev")
            .ViewRepoAsync(ShowBranches.AllActive);

        var rows = Page(new FakeRepoSnapshot(repo), 120).Split('\n');

        StringAssert.Contains(rows[0], "⌂ Work");
        StringAssert.Contains(rows[1], "● Second");
        Assert.IsFalse(rows[2].Contains('⌂'), "Nothing is checked out at Initial");
        Assert.IsFalse(rows[2].Contains('●'));
    }

    // A branch git no longer has, inferred rather than read, is named with a '~'
    [TestMethod]
    public async Task TestABranchGitNoLongerHasIsNamedWithATilde()
    {
        StringAssert.Contains(FirstRow(await Detached(), 120), "(~branch)");
    }

    // A commit two branches could equally own is named as ambiguous, which is what the '*' filter
    // searches for
    [TestMethod]
    public async Task TestAnAmbiguousTipIsNamedAsAmbiguous()
    {
        var repo = await new RepoBuilder()
            .Commit("b2", "Two", "a1")
            .Commit("b1", "One", "a1")
            .Commit("a1", "Shared")
            .LocalBranch("one", "b1", isCurrent: true)
            .LocalBranch("two", "b2")
            .ViewRepoAsync(ShowBranches.AllActive);

        StringAssert.Contains(Page(new FakeRepoSnapshot(repo), 120), "(~ambiguous)");
    }

    [TestMethod]
    public async Task TestTagsAreDrawnAfterTheBranchTips()
    {
        var repo = await new RepoBuilder()
            .Commit("c2", "Second", "c1")
            .Commit("c1", "Initial")
            .BranchWithRemote("main", "c2", isCurrent: true)
            .Tag("v1.0", "c2")
            .Tag("v0.9", "c1")
            .ViewRepoAsync();

        var rows = Page(new FakeRepoSnapshot(repo), 120).Split('\n');

        StringAssert.Contains(rows[0], "(^)(● main)[v1.0]");
        StringAssert.Contains(rows[1], "[v0.9]");
    }

    // Highlighting and selection are backgrounds rather than colors, so the row keeps its own
    // colors and only what is behind them changes

    [TestMethod]
    public async Task TestTheCurrentRowIsHighlighted()
    {
        var rows = Rows(await View(), 120, currentIndex: 1);

        Assert.IsFalse(IsHighlighted(rows[0]));
        Assert.IsTrue(IsHighlighted(rows[1]));
    }

    // The highlight is on the whole row, the graph too, so that the node of the current commit is
    // found without following the row across from the subject. It used to stop at the graph. The
    // graph keeps its branch colors on it.
    [TestMethod]
    public async Task TestTheGraphIsHighlightedWithItsRow()
    {
        var row = Rows(await View(), 120, currentIndex: 0)[0];

        Assert.AreEqual(ColorName.CursorBg, row.Fragments[0].Color.Background, "The graph rune it opens with");
        Assert.AreEqual(
            ColorName.OnCursorMagenta,
            row.Fragments[0].Color.Foreground,
            "In main's color, as it is on the cursor's row"
        );
        Assert.AreEqual(ColorName.CursorBg, row.Fragments[^1].Color.Background, "The time column it ends with");
    }

    // Hoovering a branch is the other way of saying where the user is, so the current row stops
    // being highlighted for as long as a branch is hoovered
    [TestMethod]
    public async Task TestTheCurrentRowIsNotHighlightedWhileABranchIsHoovered()
    {
        var rows = Rows(await View(), 120, currentIndex: 1, hooverBranch: "dev", hooverIndex: 1);

        Assert.IsFalse(IsHighlighted(rows[1]));
    }

    [TestMethod]
    public async Task TestSelectedRowsAreDrawnAsSelected()
    {
        var rows = Rows(await View(), 120, selection: new Selection(0, 0, 0, 1, 0));

        Assert.IsTrue(IsSelected(rows[0]));
        Assert.IsTrue(IsSelected(rows[1]));
        Assert.IsFalse(IsSelected(rows[2]));
    }

    // A selected row is marked with a '|' where the current marker would otherwise be
    [TestMethod]
    public async Task TestASelectedRowIsMarkedInsteadOfTheCurrentCommit()
    {
        var rows = Page(await View(), 120, selection: new Selection(0, 0, 0, 1, 0)).Split('\n');

        StringAssert.Contains(rows[0], "┺ | Merge branch");
    }

    // The highlight is on the whole row, see TestTheGraphIsHighlightedWithItsRow, and a selection on
    // the columns after the graph
    static bool IsHighlighted(Text row) => row.Fragments.Any(f => f.Color.Background == ColorName.CursorBg);

    static bool IsSelected(Text row) => row.Fragments.Any(f => f.Color.Background == Color.White.Foreground);

    static bool IsMarkBg(TextFragment f) => f.Color.Background == ColorName.MarkBg;

    static string Page(
        FakeRepoSnapshot view,
        int width,
        int firstRow = 0,
        int count = 20,
        Selection? selection = null,
        DiffMark? diffMark = null
    ) =>
        string.Join(
            "\n",
            Rows(view, width, firstRow, count, selection: selection, diffMark: diffMark)
                .Select(t => t.ToString().TrimEnd())
        );

    static string FirstRow(FakeRepoSnapshot view, int width) => Rows(view, width)[0].ToString().TrimEnd();

    static IReadOnlyList<Text> Rows(
        FakeRepoSnapshot view,
        int width,
        int firstRow = 0,
        int count = 20,
        int currentIndex = 0,
        string hooverBranch = "",
        int hooverIndex = -1,
        Selection? selection = null,
        DiffMark? diffMark = null,
        Config? config = null
    ) =>
        new RepoWriter(
            new BranchColorService(new FakeRepoConfig()),
            new GraphWriter(),
            diffMark ?? new DiffMark(),
            config ?? new Config()
        )
            .ToPage(view, firstRow, count, currentIndex, hooverBranch, hooverIndex, width, selection ?? NoSelection)
            .ToList();

    static readonly Selection NoSelection = new Selection(0, 0, 0, 0, 0);

    static async Task<FakeRepoSnapshot> View() => new FakeRepoSnapshot(await Fixture().ViewRepoAsync());

    static async Task<FakeRepoSnapshot> Detached() =>
        new FakeRepoSnapshot(
            await new RepoBuilder()
                .Commit("c2", "Second", "c1")
                .Commit("c1", "Initial")
                .DetachedHead("c1")
                .ViewRepoAsync()
        );

    static async Task<FakeRepoSnapshot> Diverged() =>
        new FakeRepoSnapshot(
            await new RepoBuilder()
                .Commit("r1", "Remote work", "c1")
                .Commit("l1", "Local work", "c1")
                .Commit("c1", "Initial")
                .BranchWithRemote("main", "l1", isCurrent: true, remoteTipCommit: "r1", ahead: 1, behind: 1)
                .ViewRepoAsync()
        );

    // A merge of a second branch, so the graph is 4 columns wide and there are branch tips to draw
    static RepoBuilder Fixture() =>
        new RepoBuilder()
            .Commit("c3", "Merge branch 'dev' into main", "c2", "d1")
            .Commit("d1", "Work on dev", "c1")
            .Commit("c2", "Second", "c1")
            .Commit("c1", "Initial")
            .BranchWithRemote("main", "c3", isCurrent: true)
            .LocalBranch("dev", "d1");
}
