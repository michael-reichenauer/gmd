using gmd.Common;
using gmd.Cui.Common;
using gmd.Cui.Common.Drawing;
using gmd.Cui.RepoView.Commands;
using gmd.Cui.RepoView.Menus;
using gmd.Cui.RepoView.Model;
using gmd.Server;
using gmdTest.Fixtures;
using GitOp = gmd.Git.GitOperation;

namespace gmdTest.Cui.RepoView.Menus;

// What the commit, branch and repo menus offer, and which of it is greyed out. The item builders are on
// the interfaces and read only the shown repo, so they can be asserted as a list without a driver.
//
// Worth pinning because Menu.OnCursorDown skips a disabled item: what is greyed decides how many
// key presses reach an item, which is why the end-to-end tests walk a menu to an item by its name
// (TmuxSession.SelectMenuItem) rather than by a count of moves.
[TestClass]
public class MenuItemsTest
{
    [TestMethod]
    public async Task TestTheBranchMenuOfAnotherBranchOffersEverything()
    {
        Assert.AreEqual(
            """
            Switch to Branch  [s]
            Merge dev into main  [e]
            Merge main into dev  [⇧e]
            Rebase onto >  (disabled)
            Pull  [u]  (disabled)
            Publish
            ---
            Create Branch ...  [b]
            Create Worktree ...
            Rename Branch ...
            Delete Branch ...
            Undo Last Change  (disabled)
            ---
            Diff Branch to >  [d]
            Open Branch in Browser  (disabled)
            Create Pull Request in Browser  (disabled)
            ---
            Hide Branch  [h]
            Change Branch Color  [g]
            ---
            Repo Menu >  [⇧m]
            """,
            Items(BranchMenuOf(await ViewOf(Fixture())).GetBranchMenuItems("dev"))
        );
    }

    // The commit menu, grouped by what its items do: write commits, look at this one, take it to a
    // branch, and the sub menus of the rest. On main's last commit, a merge not pushed, with nothing
    // to commit.
    [TestMethod]
    public async Task TestTheCommitMenuIsGroupedByWhatItsItemsDo()
    {
        var view = await ViewOf(Fixture());

        Assert.AreEqual(
            """
            Commit ...  [c]  (disabled)
            Amend ...  [a]
            Squash ...  (disabled)
            Reorder >  (disabled)
            Move to New Branch ...  (disabled)
            ---
            Commit Details  [Enter]
            Commit Diff  [d]
            Mark for Diff
            File History ...
            Blame File ...
            ---
            Create Branch from Commit ...  [b]
            Switch to Commit  (disabled)
            Merge Commit into main
            Cherry Pick into main
            Set Commit Branch Manually ...
            ---
            Undo >
            Stash >
            Tag >
            Copy >  [Ctrl-C]
            Open Commit in Browser
            ---
            Branches >
            Repo Menu >  [⇧m]
            """,
            Items(CommitMenuOf(view).GetCommitMenuItems(view.Repo.ViewCommits[0].Id))
        );
    }

    // On another commit than the last, the item with the 'a' key says it amends the last commit, of
    // the current branch, beside the one that amends this commit. It read as amending this one.
    [TestMethod]
    public async Task TestTheAmendOfTheLastCommitSaysSoInTheMenuOfAnother()
    {
        var view = await ViewOf(Fixture());
        var items = CommitMenuOf(view).GetCommitMenuItems(RepoBuilder.Sha("d1"));

        StringAssert.Contains(
            Items(items),
            """
            Amend Last Commit of main ...  [a]
            Amend d1000000 ...  (disabled)
            """
        );
    }

    // Its Undo: the branch's last change, then the undos of commits, the discards of uncommitted
    // changes, and what brings back what was thrown away
    [TestMethod]
    public async Task TestTheUndoSubMenuIsGroupedByWhatItTakesBack()
    {
        var view = await ViewOf(Fixture());
        var items = CommitMenuOf(view).GetCommitMenuItems(view.Repo.ViewCommits[0].Id);

        Assert.AreEqual(
            """
            Undo Last Change
            ---
            Revert Commit
            Drop c3000000
            Uncommit Last Commit
            Uncommit c3000000 and Newer
            Reset Branch to c3000000 ...
            ---
            Discard Changes in a File
            Discard Changes in Binary Files
            Discard All Changes ...
            ---
            Recover Lost Commits ...
            Restore Deleted Branch ...
            Restore Discarded Changes ...
            """,
            Outline(items.OfType<SubMenu>().First(m => m.Text == "Undo").Children)
        );
    }

    // An operation git stopped part way through is backed out of first in Undo too, where one looks
    // to back out, as at the top of the repo menu: a merge with conflicts, or one with none whose
    // commit was not made, and a rebase
    [TestMethod]
    [DataRow(1, GitOp.Merge, true, "Abort Merge")]
    [DataRow(0, GitOp.Merge, true, "Abort Merge")]
    [DataRow(1, GitOp.Rebase, false, "Abort Rebase")]
    public async Task TestAStoppedOperationIsAbortedFirstInUndo(
        int conflicted,
        GitOp operation,
        bool isFinishedByCommit,
        string abort
    )
    {
        var view = await ViewOf(
            Fixture().WithStatus(conflicted: conflicted, operation: operation, isFinishedByCommit: isFinishedByCommit)
        );
        var items = CommitMenuOf(view).GetCommitMenuItems(view.Repo.ViewCommits[0].Id);

        StringAssert.StartsWith(
            Outline(items.OfType<SubMenu>().First(m => m.Text == "Undo").Children),
            $"{abort}\n---\nUndo Last Change"
        );
    }

    // The current branch cannot be switched to, merged with itself, renamed or deleted, and 'main'
    // is what the branch structure is worked out from, so its color is not the user's to change
    [TestMethod]
    public async Task TestTheCurrentBranchOffersMuchLess()
    {
        Assert.AreEqual(
            """
            Switch to Branch  [s]  (disabled)
            Merge into main >  [e]  (disabled)
            Merge main into >  [⇧e]  (disabled)
            Rebase onto >  (disabled)
            Pull  [u]  (disabled)
            Push  [p]  (disabled)
            ---
            Create Branch ...  [b]
            Create Worktree ...
            Rename Branch ...  (disabled)
            Delete Branch ...  (disabled)
            Undo Last Change  (disabled)
            ---
            Diff Branch to >  [d]  (disabled)
            Open Branch in Browser
            Create Pull Request in Browser  (disabled)
            ---
            Hide Branch  [h]  (disabled)
            Change Branch Color  [g]  (disabled)
            ---
            Repo Menu >  [⇧m]
            """,
            Items(BranchMenuOf(await ViewOf(Fixture())).GetBranchMenuItems("main"))
        );
    }

    // The main branch is always shown, so its Hide Branch is greyed out, saying so: it did nothing
    [TestMethod]
    public async Task TestTheMainBranchCannotBeHidden()
    {
        var items = BranchMenuOf(await ViewOf(Fixture())).GetBranchMenuItems("main").ToList();

        Assert.AreEqual("'main' is the main branch, which is always shown", WhyNot(items, "Hide Branch"));
    }

    // A branch checked out in another worktree can be neither checked out, pulled, merged into
    // nor deleted from here, git refuses each of those; so the switch item opens that worktree
    // instead, and the rest is greyed out. Merging it *into* the current branch is fine.
    [TestMethod]
    public async Task TestABranchInAnotherWorktreeOffersOpeningItAndLittleThatMovesIt()
    {
        Assert.AreEqual(
            """
            Open Worktree /home/me/repo-dev  [s]
            Merge dev into main  [e]
            Merge main into dev  [⇧e]  (disabled)
            Rebase onto >  (disabled)
            Pull  [u]  (disabled)
            Publish
            ---
            Create Branch ...  [b]
            Create Worktree ...
            Rename Branch ...
            Delete Branch ...  (disabled)
            Undo Last Change  (disabled)
            ---
            Diff Branch to >  [d]
            Open Branch in Browser  (disabled)
            Create Pull Request in Browser  (disabled)
            ---
            Hide Branch  [h]
            Change Branch Color  [g]
            ---
            Repo Menu >  [⇧m]
            """,
            Items(BranchMenuOf(await ViewOf(Fixture().Worktree("/home/me/repo-dev", "dev"))).GetBranchMenuItems("dev"))
        );
    }

    // A long path keeps its end, which is what tells worktrees apart
    [TestMethod]
    public async Task TestALongWorktreePathIsCutFromTheStart()
    {
        var path = "/home/someone/projects/repository/.claude/worktrees/dev";
        var items = Items(BranchMenuOf(await ViewOf(Fixture().Worktree(path, "dev"))).GetBranchMenuItems("dev"));

        StringAssert.StartsWith(items, "Open Worktree ┅pository/.claude/worktrees/dev  [s]\n");
    }

    // From the current branch's side: it can merge the held branch into itself, but not itself
    // into it, since that would check it out
    [TestMethod]
    public async Task TestTheCurrentBranchCanMergeInButNotIntoABranchInAnotherWorktree()
    {
        var view = await ViewOf(Fixture().Worktree("/home/me/repo-dev", "dev"), "dev");

        var items = Items(BranchMenuOf(view).GetBranchMenuItems("main"));

        StringAssert.Contains(items, "Merge into main >  [e]\n");
        StringAssert.Contains(items, "Merge main into >  [⇧e]  (disabled)");
    }

    // The same menu shown from the Branches sub menu, which already has the repo menu next to it
    [TestMethod]
    public async Task TestTheLimitedBranchMenuDropsTheWaysOutOfIt()
    {
        var menu = BranchMenuOf(await ViewOf(Fixture()));

        var dropped = Titles(menu.GetBranchMenuItems("dev")).Except(Titles(menu.GetBranchMenuItems("dev", true)));

        CollectionAssert.AreEqual(new[] { "Repo Menu" }, dropped.ToArray());
    }

    // The point of the class comment: the same menu is a different number of key presses away from
    // its items depending on the branch, because the cursor skips what is greyed out
    [TestMethod]
    public async Task TestHowMuchIsEnabledDependsOnTheBranch()
    {
        var menu = BranchMenuOf(await ViewOf(Fixture()));

        Assert.AreEqual(12, EnabledCount(menu.GetBranchMenuItems("dev")));
        Assert.AreEqual(4, EnabledCount(menu.GetBranchMenuItems("main")));
    }

    [TestMethod]
    public async Task TestTheShownBranchesAreListedWithTheCurrentOneMarked()
    {
        var view = await ViewOf(Fixture(), "dev");

        Assert.AreEqual(
            """
            ●   main >
                dev >
            ---
            Show Branch >  [⇧→, v]
            Hide All Branches
            Undo Show or Hide  [Backspace]  (disabled)
            """,
            Items(BranchMenuOf(view).GetShownBranchesItems())
        );
    }

    // What the ✦ in the application bar opens: the hidden branches with new commits or that are new
    // themselves, after an item showing them all. Listing them is seeing them, so there is no item to
    // mark them seen.
    [TestMethod]
    public async Task TestTheNewsMenuListsTheHiddenBranchesWithSomethingNew()
    {
        var view = await ViewOf(Fixture());
        view.HiddenNews =
        [
            new HiddenBranchNews(view.Repo.BranchByName["dev"], 2),
            new HiddenBranchNews(view.Repo.BranchByName["origin/main"], 0, IsNew: true),
        ];

        Assert.AreEqual(
            """
            Show All New
            dev (2 new)
            main (new branch)
            """,
            Items(BranchMenuOf(view).GetHiddenNewsItems())
        );
    }

    // The New group of Show Branch lists the same, and opening it is looking at them
    [TestMethod]
    public async Task TestTheNewGroupOfShowBranchListsTheNewsAndSeesThemOnOpening()
    {
        var view = await ViewOf(Fixture());
        view.HiddenNews = [new HiddenBranchNews(view.Repo.BranchByName["dev"], 2)];

        var group = BranchMenuOf(view).GetShowBranchItems().OfType<SubMenu>().First(m => m.Text.Trim() == "New");

        Assert.AreEqual("dev (2 new)", Items(group.Children));
        Assert.IsNotNull(group.OnOpen, "Marks them seen");
    }

    // Once a branch has been shown or hidden, the undo item names what Backspace would undo
    [TestMethod]
    public async Task TestTheUndoItemNamesTheLastShowOrHide()
    {
        var view = await ViewOf(Fixture(), "dev");
        view.ShownHistory.Add(["main", "dev"], ["main"], "Hide", "'dev'", "dev");

        StringAssert.Contains(Items(BranchMenuOf(view).GetShownBranchesItems()), "Undo Hide 'dev'  [Backspace]");
    }

    // The order is the current branch, then the branch it was branched from and so on, and the
    // rest by name after those, rather than the order the graph happens to draw them in
    [TestMethod]
    public async Task TestTheShownBranchesStartWithTheCurrentBranchAndItsAncestors()
    {
        var view = await ViewOf(BranchedFixture(), "dev", "feature", "alpha");

        Assert.AreEqual(
            """
            ●   dev >
                main >
                alpha >
                feature >
            ---
            Show Branch >  [⇧→, v]
            Hide All Branches
            Undo Show or Hide  [Backspace]  (disabled)
            """,
            Items(BranchMenuOf(view).GetShownBranchesItems())
        );
    }

    // The ways of choosing a branch to show: the branches of the commit the cursor is on, then the
    // sub menus of all of them
    [TestMethod]
    public async Task TestTheShowBranchItemsOfferTheCommitsBranchesAndThenAllOfThem()
    {
        // The texts are indented, which is how the list is laid out under the branch it starts with
        var items = Titles(BranchMenuOf(await ViewOf(Fixture())).GetShowBranchItems()).Select(t => t.Trim()).ToList();

        CollectionAssert.AreEqual(
            new[] { "Recent", "Active", "My Active", "Active and Deleted" },
            items.Skip(1).ToArray()
        );
        StringAssert.Contains(items[0], "dev", "The branch of the commit the cursor is on");
    }

    // A branch with no commits of its own yet branches out at its tip, and is offered there as any
    // branch branching out is, marked '╯' as the graph marks it
    [TestMethod]
    public async Task TestABranchWithNoCommitsOfItsOwnIsOfferedWhereItBranchesOut()
    {
        var view = await ViewOf(
            new RepoBuilder()
                .Commit("c3", "Third", "c2")
                .Commit("c2", "Second", "c1")
                .Commit("c1", "Initial")
                .BranchWithRemote("main", "c3", isCurrent: true)
                .LocalBranch("testing", "c2")
        );
        view.CurrentIndex = 1; // On 'Second'

        Assert.AreEqual("  ╯ testing", Titles(BranchMenuOf(view).GetShowBranchItems())[0]);
    }

    // A stopped operation heads the repo menu, since it is the most urgent thing about the repo
    // while it lasts, and self-hides when there is none

    [TestMethod]
    public async Task TestNoOperationAddsNothingToTheRepoMenu()
    {
        Assert.AreEqual("", Items(RepoMenuOf(await ViewOf(Fixture())).GetOperationItems()));
    }

    [TestMethod]
    public async Task TestAStoppedRebaseIsNamedWithHowFarItHasGot()
    {
        var view = await ViewOf(
            Fixture()
                .WithStatus(
                    conflicted: 2,
                    operation: GitOp.Rebase,
                    operationBranchName: "dev",
                    operationStep: 3,
                    operationTotal: 7,
                    isFinishedByCommit: false
                )
        );

        Assert.AreEqual(
            """
            --- Rebase 'dev' (3 of 7)  ·  2 conflicts ---
            Resolve Conflicts
            Continue Rebase
            Skip This Commit
            Abort Rebase
            ---
            """,
            Items(RepoMenuOf(view).GetOperationItems())
        );
    }

    // A merge has no 'Continue' — committing is what finishes one — and nothing to skip. They are
    // left out rather than greyed, since neither could ever apply to a merge. Resolving comes first
    // while there are conflicts, since they are what keep it from being finished.
    [TestMethod]
    public async Task TestAStoppedMergeOffersOnlyAbort()
    {
        var view = await ViewOf(Fixture().WithStatus(conflicted: 1, operation: GitOp.Merge, isFinishedByCommit: true));

        Assert.AreEqual(
            """
            --- Merge  ·  1 conflict ---
            Resolve Conflicts
            Abort Merge
            ---
            """,
            Items(RepoMenuOf(view).GetOperationItems())
        );
    }

    [TestMethod]
    public async Task TestTheOperationItemsHeadTheRepoMenu()
    {
        var view = await ViewOf(Fixture().WithStatus(conflicted: 1, operation: GitOp.Merge, isFinishedByCommit: true));

        StringAssert.StartsWith(Items(RepoMenuOf(view).GetRepoMenuItems()), "--- Merge  ·  1 conflict ---");
    }

    [TestMethod]
    public async Task TestTheRepoMenuIsTheUsualListWhenNothingIsInProgress()
    {
        Assert.AreEqual(
            """
            Pull All Branches  [⇧u]  (disabled)
            Push All Branches  [⇧p]  (disabled)
            Show Branch >  [⇧→, v]
            Search ...  [f]
            Next Match  [n]  (disabled)
            Previous Match  [⇧n]  (disabled)
            Show Merge Subjects  [l]
            Refresh  [r]
            Worktrees ...  [w]
            Delete Merged Branches ...
            Clean Working Folder ...
            Open Repository in Browser
            Open, Clone or Init Repo >  [o]
            Config ...
            Help >
            Quit  [q, Esc]
            """,
            Items(RepoMenuOf(await ViewOf(Fixture())).GetRepoMenuItems())
        );
    }

    // Where to learn about gmd and tell about it, the help first, which '?' opens too
    [TestMethod]
    public async Task TestTheHelpMenu()
    {
        var help = RepoMenuOf(await ViewOf(Fixture()))
            .GetRepoMenuItems()
            .OfType<SubMenu>()
            .Single(m => m.Text == "Help");

        Assert.AreEqual(
            """
            Help  [?, F1]
            What's New
            ---
            Report a Bug
            Suggest an Improvement
            ---
            View Log
            Copy Log
            ---
            About
            """,
            Items(help.Children)
        );
    }

    // The recent repositories by name and path, as the start page lists them, and numbered, so 'o'
    // and a number opens one. The open one is greyed out with no number, so 'o 1' is the one before.
    // A recent folder that is no longer a repository is left out. The folders are '.git' folders in
    // the temp folder, which is all the listing looks at.
    [TestMethod]
    public async Task TestTheOpenMenuListsTheRecentRepositoriesNumbered()
    {
        var root = Path.Join(Path.GetTempPath(), $"gmdTest-open-{Guid.NewGuid():N}");
        try
        {
            string Repo(string name)
            {
                Directory.CreateDirectory(Path.Join(root, name, ".git"));
                return Path.Join(root, name);
            }
            var gmd = Repo("gmd");
            var web = Repo("web-shop");
            var dotfiles = Repo("dotfiles");
            var config = new Config { RecentFolders = [gmd, web, Path.Join(root, "gone"), dotfiles] };
            var view = await ViewOf(Fixture().AtPath(gmd));

            var open = (SubMenu)
                RepoMenuOf(view, config).GetRepoMenuItems().First(i => i.Text == "Open, Clone or Init Repo");

            Assert.AreEqual(
                """
                gmd  <root>/gmd  (disabled)
                web-shop  <root>/web-shop  [1]
                dotfiles  <root>/dotfiles  [2]
                ---
                Browse ...
                Clone ...
                Init ...
                """,
                Items(open.Children).Replace(root, "<root>")
            );
            Assert.AreEqual("This repository is already open", WhyNot(open.Children.ToList(), "gmd"));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    // Push All and Pull All follow the rules of the ▲ and ▼ menus and of their keys: offered when
    // there is something to push or pull. Uncommitted changes leave the current branch unpulled,
    // since 'git pull' would move the working tree from under them, but not the others, which are
    // fetched, and the menu greyed Pull All out with any change while Shift-U pulled them. A push
    // sends commits and leaves the changes where they are.
    [TestMethod]
    public async Task TestUncommittedChangesLeaveTheOtherBranchesToPullAndPush()
    {
        var view = await ViewOf(
            Fixture()
                .Commit("o1", "Old on origin", "c1")
                .BranchWithRemote("old", "c1", remoteTipCommit: "o1", behind: 1)
                .WithStatus(modified: 1),
            "old"
        );
        var items = Items(RepoMenuOf(view).GetRepoMenuItems());

        StringAssert.Contains(items, "Pull All Branches  [⇧u]\n");
    }

    [TestMethod]
    public async Task TestUncommittedChangesLeaveNothingToPullWhenOnlyTheCurrentBranchIsBehind()
    {
        var view = await ViewOf(
            new RepoBuilder()
                .Commit("r1", "Remote", "c1")
                .Commit("c1", "Initial")
                .BranchWithRemote("main", "c1", isCurrent: true, remoteTipCommit: "r1", behind: 1)
                .WithStatus(modified: 1)
        );

        StringAssert.Contains(Items(RepoMenuOf(view).GetRepoMenuItems()), "Pull All Branches  [⇧u]  (disabled)");
        Assert.AreEqual(
            "Commit or stash the changes first, then pull 'main'",
            BranchPushPullCommands.WhyNoPull(view.Repo)
        );
    }

    // What does block a push is a merge or rebase stopped part way through, the branch being
    // unfinished, or HEAD not even on it
    [TestMethod]
    public async Task TestAnOperationInProgressDisablesPushAll()
    {
        var view = await ViewOf(Fixture().WithStatus(conflicted: 1, operation: GitOp.Merge, isFinishedByCommit: true));

        StringAssert.Contains(Items(RepoMenuOf(view).GetRepoMenuItems()), "Push All Branches  [⇧p]  (disabled)");
    }

    // 'Pull' is a fetch for a branch that is not current, and git only fast-forwards one,
    // so a diverged branch cannot be updated from here at all and is greyed out. Offering it was
    // the bug: the fetch was rejected as non fast-forward every time.
    [TestMethod]
    public async Task TestADivergedBranchThatIsNotCurrentCanNotBePulled()
    {
        var items = Items(BranchMenuOf(await ViewOf(DivergedFixture(), "dev")).GetBranchMenuItems("dev"));

        StringAssert.Contains(items, "Pull  [u]  (disabled)");
    }

    // The current branch is pulled with 'git pull', which merges rather than fast-forwards, so the
    // same diverged branch is offered when it is the one checked out
    [TestMethod]
    public async Task TestADivergedCurrentBranchCanBePulled()
    {
        var items = Items(BranchMenuOf(await ViewOf(DivergedCurrentFixture())).GetBranchMenuItems("main"));

        StringAssert.Contains(items, "Pull  [u]\n");
    }

    // What a click on ▲ in the application bar offers. It used to push every shown branch there and
    // then; now it is a menu, the current branch or all of them.
    [TestMethod]
    public async Task TestThePushMenuOffersTheCurrentBranchOrAll()
    {
        Assert.AreEqual(
            """
            Push Current Branch  [p]
            Push All Branches  [⇧p]
            """,
            Items(BranchMenuOf(await ViewOf(AheadFixture())).GetPushItems())
        );
    }

    // ... and a diverged current branch is not offered a push at all: it would have to be a force
    // push, which 'p' asks about first, and that should not be a click away
    [TestMethod]
    public async Task TestThePushMenuOffersNoPushOfADivergedBranch()
    {
        Assert.AreEqual(
            """
            Push Current Branch  [p]  (disabled)
            Push All Branches  [⇧p]  (disabled)
            """,
            Items(BranchMenuOf(await ViewOf(DivergedCurrentFixture())).GetPushItems())
        );
    }

    // What a click on ▼ offers, the mirror of ▲. A diverged current branch can be pulled, since the
    // current branch is pulled with 'git pull', which merges.
    [TestMethod]
    public async Task TestThePullMenuOffersTheCurrentBranchOrAll()
    {
        Assert.AreEqual(
            """
            Pull Current Branch  [u]
            Pull All Branches  [⇧u]
            """,
            Items(BranchMenuOf(await ViewOf(DivergedCurrentFixture())).GetPullItems())
        );
    }

    // Uncommitted changes leave both, as they do the keys: a push leaves the changes where they are
    [TestMethod]
    public async Task TestUncommittedChangesLeaveThePushMenu()
    {
        Assert.AreEqual(
            """
            Push Current Branch  [p]
            Push All Branches  [⇧p]
            """,
            Items(BranchMenuOf(await ViewOf(AheadFixture().WithStatus(modified: 1))).GetPushItems())
        );
    }

    // The keys that pick an item of the branch menu while it is open, which are the keys it shows,
    // in both cases: 'u' and 'U' pull this branch, since the menu no longer has Pull All Branches,
    // which 'U' picked, and 'd' opens the diff sub menu. The key of a greyed out item (Pull here,
    // which has nothing to pull) says why rather than run it.
    [TestMethod]
    public async Task TestTheBranchMenuKeysPickTheItemsShowingThem()
    {
        var items = BranchMenuOf(await ViewOf(Fixture()))
            .GetBranchMenuItems("dev")
            .Select(i => i with { IsDisabled = IsDisabled(i) })
            .ToList();

        var picked = MenuShortcuts
            .Of(items)
            .OrderBy(k => k.Value)
            .Select(k => $"{KeyName(k.Key)} {items[k.Value].Text}{(items[k.Value].IsDisabled ? "  (says why)" : "")}");

        Assert.AreEqual(
            """
            s Switch to Branch
            S Switch to Branch
            e Merge dev into main
            E Merge main into dev
            u Pull  (says why)
            U Pull  (says why)
            b Create Branch ...
            B Create Branch ...
            d Diff Branch to
            D Diff Branch to
            h Hide Branch
            H Hide Branch
            g Change Branch Color
            G Change Branch Color
            M Repo Menu
            """,
            string.Join("\n", picked)
        );
    }

    // A greyed out item says why when it is picked anyway, naming the condition that failed
    [TestMethod]
    public async Task TestGreyedOutItemsSayWhy()
    {
        var items = BranchMenuOf(await ViewOf(Fixture())).GetBranchMenuItems("main").ToList();

        Assert.AreEqual("Already on 'main'", WhyNot(items, "Switch to Branch"));
        Assert.AreEqual("The main branch cannot be deleted", WhyNot(items, "Delete Branch ..."));
        Assert.AreEqual("The main branch is always magenta", WhyNot(items, "Change Branch Color"));
        Assert.AreEqual("Nothing to pull on 'main'", WhyNot(items, "Pull"));
    }

    // Uncommitted changes are the reason most items are greyed out, and they say so
    [TestMethod]
    public async Task TestChangesAreSaidToBeWhyMergingIsGreyedOut()
    {
        var items = BranchMenuOf(await ViewOf(Fixture().WithStatus(modified: 1))).GetBranchMenuItems("dev").ToList();

        Assert.AreEqual("Commit or stash the changes first", WhyNot(items, "Merge dev into main"));
        Assert.AreEqual("Commit or stash the changes first", WhyNot(items, "Diff Branch to"));
    }

    // A diverged current branch cannot be pushed from the ▲ menu, and it says what to do instead
    [TestMethod]
    public async Task TestTheGreyedOutPushOfADivergedBranchSaysWhatToDo()
    {
        var items = BranchMenuOf(await ViewOf(DivergedCurrentFixture())).GetPushItems().ToList();

        Assert.AreEqual(
            "The remote has commits to pull first (u), or 'p' asks to force the push",
            WhyNot(items, "Push Current Branch")
        );
    }

    // A branch not on origin yet, here the current one, has Publish in place of Push, with no key,
    // which 'p' points at; the ▲ menu says so too, where it said there was nothing to push
    [TestMethod]
    public async Task TestABranchNotOnOriginIsPublishedFromItsMenuWithNoKey()
    {
        var view = await ViewOf(BranchedFixture());
        var items = BranchMenuOf(view).GetBranchMenuItems("dev").ToList();

        StringAssert.Contains(Items(items), "Pull  [u]  (disabled)\nPublish\n---");
        Assert.IsFalse(MenuShortcuts.Of(items).Values.Any(i => items[i].Text == "Publish"));
        Assert.AreEqual(
            "'dev' is not on origin yet: Publish in its branch menu publishes it",
            WhyNot(BranchMenuOf(view).GetPushItems().ToList(), "Push Current Branch")
        );
    }

    [TestMethod]
    public async Task TestNoNewReleaseAddsNothingToTheMenu()
    {
        Assert.AreEqual("", Items(RepoMenuOf(await ViewOf(Fixture())).GetNewReleaseItems()));
    }

    // A new version is offered as on the start page: under 'Update available', in green. Built from
    // the version alone, since a test run never has one to offer (a Debug build is a dev instance).
    [TestMethod]
    public void TestANewReleaseIsOfferedUnderAHeadingInGreen()
    {
        var items = RepoMenu.NewReleaseItems("1.5.1450.12", () => { }).ToList();

        Assert.AreEqual(
            """
            --- Update available ---
            Update to Gmd 1.5.1450.12 ...
            ---
            """,
            Items(items)
        );
        Assert.AreEqual(Color.BrightGreen, items[1].TextColor);
        Assert.AreEqual("", Items(RepoMenu.NewReleaseItems("", () => { })));
    }

    // One line per item: the text, its shortcut, and '(disabled)' where the menu would grey it out.
    // Mirrors the rule in Menu.Show, which is IsDisabled, CanExecute and an empty sub menu.
    static string Items(IEnumerable<MenuItem> items) =>
        string.Join(
            "\n",
            items.Select(i =>
            {
                // A separator is never something to pick, so it is drawn as one rather than as the
                // disabled item its 'CanExecute' returning false would otherwise make it
                if (i is MenuSeparator)
                    return i.Text == "" ? "---" : $"--- {i.Text} ---";

                var shortcut = i.Shortcut == "" ? "" : $"  [{i.Shortcut}]";
                var detail = i.Detail == "" ? "" : $"  {i.Detail}";
                return $"{i.Text}{detail}{(i is SubMenu ? " >" : "")}{shortcut}{(IsDisabled(i) ? "  (disabled)" : "")}";
            })
        );

    // The texts alone, and '---' for a separator, for the items whose greying out reads commands the
    // menus here are made without
    static string Outline(IEnumerable<MenuItem> items) =>
        string.Join("\n", items.Select(i => i is MenuSeparator ? "---" : i.Text));

    static string KeyName(Terminal.Gui.Input.Key key) => key.AsRune.ToString();

    // The reason a greyed out item gives, which it only has to while it is greyed out
    static string WhyNot(IReadOnlyList<MenuItem> items, string text)
    {
        var item = items.First(i => i.Text == text);
        Assert.IsTrue(IsDisabled(item), $"'{text}' should be greyed out");
        return item.WhyNot?.Invoke() ?? "(no reason)";
    }

    static bool IsDisabled(MenuItem i) =>
        i.IsDisabled || !(i.CanExecute?.Invoke() ?? true) || (i is SubMenu sm && !sm.Children.Any());

    static IReadOnlyList<string> Titles(IEnumerable<MenuItem> items) =>
        items.Where(i => i is not MenuSeparator).Select(i => i.Text).ToList();

    static int EnabledCount(IEnumerable<MenuItem> items) => items.Count(i => i is not MenuSeparator && !IsDisabled(i));

    // The show/hide branch items ask the server which branches a commit is on, which is a pure
    // function of the repo, so the real one is used
    static async Task<FakeRepoSnapshot> ViewOf(RepoBuilder builder, params string[] showBranches) =>
        new FakeRepoSnapshot(await builder.ViewRepoAsync(showBranches), builder.Config, builder.NewServer());

    static IBranchMenu BranchMenuOf(FakeRepoSnapshot view) => MenusOf(view).Branch;

    static ICommitMenu CommitMenuOf(FakeRepoSnapshot view)
    {
        var (repoMenu, branchMenu, commands) = MenusOf(view);
        return new CommitMenu(repoMenu, branchMenu, view, commands, new DiffMark());
    }

    static IRepoMenu RepoMenuOf(FakeRepoSnapshot view, Config? config = null) => MenusOf(view, config).Repo;

    // The repo menu and the branch menu, which have each other's items, made as RepoViewMenus makes
    // them
    static (IRepoMenu Repo, IBranchMenu Branch, CommandContext Commands) MenusOf(
        FakeRepoSnapshot view,
        Config? config = null
    )
    {
        var commands = Commands(view);
        IBranchMenu? branchMenu = null;
        var repoMenu = new RepoMenu(view, commands, config ?? new Config(), null!, () =>
            branchMenu!.GetShowBranchSubMenu()
        );
        branchMenu = new BranchMenu(repoMenu, view, commands);
        return (repoMenu, branchMenu, commands);
    }

    // The command classes the menus are made with. Only RepoCommands' OperationName and
    // OperationSummary are called while the items are built, and both read nothing but the shown
    // repo's status, so the rest of RepoCommands, and the other two, are never reached.
    static CommandContext Commands(FakeRepoSnapshot view)
    {
        var commands = FakeRepoView.Context(view);
        commands.RepoCmds = new RepoCommands(
            commands,
            null!,
            null!,
            null!,
            null!,
            null!,
            null!,
            null!,
            new Config(),
            null!,
            null!,
            _ => null!,
            null!
        );
        return commands;
    }

    // 'dev' is current and branched from 'main', 'feature' from 'dev' and 'alpha' from 'main',
    // so the branch order the graph draws is not the order the chain of the current branch is
    static RepoBuilder BranchedFixture() =>
        new RepoBuilder()
            .Commit("f1", "Work on feature", "d1")
            .Commit("a1", "Work on alpha", "c2")
            .Commit("d1", "Work on dev", "c2")
            .Commit("c2", "Second", "c1")
            .Commit("c1", "Initial")
            .BranchWithRemote("main", "c2")
            .LocalBranch("dev", "d1", isCurrent: true)
            .LocalBranch("feature", "f1")
            .LocalBranch("alpha", "a1");

    // 'dev' has a local and a remote commit both, i.e. the branch a fetch cannot fast-forward.
    // 'main' is current and synced, so 'dev' is diverged without being the current branch.
    static RepoBuilder DivergedFixture() =>
        new RepoBuilder()
            .Commit("d2", "Dev local", "c2")
            .Commit("d1", "Dev remote", "c2")
            .Commit("c2", "Second", "c1")
            .Commit("c1", "Initial")
            .BranchWithRemote("main", "c2", isCurrent: true)
            .BranchWithRemote("dev", "d2", remoteTipCommit: "d1", ahead: 1, behind: 1);

    // The same divergence, on the current branch this time
    static RepoBuilder DivergedCurrentFixture() =>
        new RepoBuilder()
            .Commit("l1", "Local 1", "c2")
            .Commit("r1", "Remote 1", "c2")
            .Commit("c2", "Second", "c1")
            .Commit("c1", "Initial")
            .BranchWithRemote("main", "l1", isCurrent: true, remoteTipCommit: "r1", ahead: 1, behind: 1);

    // 'main' is current with one commit not yet pushed
    static RepoBuilder AheadFixture() =>
        new RepoBuilder()
            .Commit("l1", "Local 1", "c1")
            .Commit("c1", "Initial")
            .BranchWithRemote("main", "l1", isCurrent: true, remoteTipCommit: "c1", ahead: 1);

    static RepoBuilder Fixture() =>
        new RepoBuilder()
            .Commit("c3", "Merge branch 'dev' into main", "c2", "d1")
            .Commit("d1", "Work on dev", "c1")
            .Commit("c2", "Second", "c1")
            .Commit("c1", "Initial")
            .BranchWithRemote("main", "c3", isCurrent: true)
            .LocalBranch("dev", "d1");
}
