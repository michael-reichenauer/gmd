using gmd.Git;
using gmd.Git.Private;
using gmd.Server.Private.Augmented.Private;
using gmdTest.Fixtures;
using StepKind = gmd.Server.StepKind;

namespace gmdTest.Git;

// A thin layer of tests that run the real git executable against a throwaway repository, which
// is what the FakeCmd tests cannot do: they are the canary for git version and output format
// drift, since nothing here is canned. They are deliberately few and small, one per round trip.
//
// The tests are in their own category, so they can be excluded when only the fast tests are
// wanted:  scripts/test --filter "TestCategory!=Integration"
[TestClass]
[TestCategory("Integration")]
public class GitIntegrationTest
{
    TempRepo repo = null!;

    [TestInitialize]
    public async Task Init() => repo = await TempRepo.CreateAsync();

    [TestCleanup]
    public void Cleanup() => repo.Dispose();

    [TestMethod]
    public async Task TestVersion()
    {
        var version = Value(await repo.Git.GetVersionAsync());

        // The 'git version ' prefix is trimmed off, leaving e.g. '2.55.0'
        StringAssert.Matches(version, new System.Text.RegularExpressions.Regex(@"^\d+\.\d+"));
    }

    // The reflog is read as git writes it: a branch started with 'checkout -b' says it was created
    // from HEAD, HEAD's own reflog says which branch that was, and each commit is on the branch it
    // was made on
    [TestMethod]
    public async Task TestReflogRecordsWhereBranchesStartedAndCommitsWereMade()
    {
        var c1 = await repo.CommitFileAsync("file.txt", "one\n", "Initial");
        await repo.GitAsync("checkout -b feature");
        var f1 = await repo.CommitFileAsync("file.txt", "two\n", "Feature work");

        var entries = Value(await repo.Git.GetReflogAsync(repo.Path));

        CollectionAssert.IsSubsetOf(
            new[]
            {
                new ReflogEntry(f1, "refs/heads/feature", 0, "commit: Feature work"),
                new ReflogEntry(c1, "refs/heads/feature", 1, "branch: Created from HEAD"),
                new ReflogEntry(c1, "refs/heads/main", 0, "commit (initial): Initial"),
                new ReflogEntry(f1, "HEAD", 0, "commit: Feature work"),
                new ReflogEntry(c1, "HEAD", 1, "checkout: moving from main to feature"),
            },
            entries.ToArray()
        );
    }

    // Only the reflogs the branch inference reads, the local branches' and every worktree's HEAD's,
    // and not the remote branches', which every fetch adds to, nor the stash's
    [TestMethod]
    public async Task TestReflogIsReadForTheLocalBranchesAndHeadsOnly()
    {
        await repo.CommitFileAsync("file.txt", "one\n", "Initial");
        await repo.AddOriginAsync();
        await repo.GitAsync("push -u origin main");
        await repo.CommitFileAsync("file.txt", "two\n", "Second");
        await repo.GitAsync("push");
        repo.WriteFile("file.txt", "three\n");
        await repo.GitAsync("stash");
        await repo.AddWorktreeAsync("dev");

        var refs = Value(await repo.Git.GetReflogAsync(repo.Path)).Select(e => e.Ref).Distinct().ToList();

        CollectionAssert.AreEquivalent(
            new[]
            {
                "HEAD",
                "refs/heads/main",
                "refs/heads/dev",
                "worktrees/" + Path.GetFileName(repo.WorktreePath("dev")) + "/HEAD",
            },
            refs,
            string.Join(", ", refs)
        );

        // And from the linked worktree, where HEAD is its own and the main worktree's has a name
        var linked = repo.WorktreePath("dev");
        Assert.AreEqual(
            "worktrees/" + Path.GetFileName(linked) + "/HEAD",
            gmd.Git.Private.ReflogService.OwnHeadName(linked)
        );
        refs = Value(await repo.Git.GetReflogAsync(linked)).Select(e => e.Ref).Distinct().ToList();

        CollectionAssert.AreEquivalent(
            new[] { "HEAD", "refs/heads/main", "refs/heads/dev", "main-worktree/HEAD" },
            refs,
            string.Join(", ", refs)
        );
    }

    // What Undo names each change by is the branch reflog's message, so each way of moving a branch
    // is made for real here and classified, newest first, as git lists them
    [TestMethod]
    public async Task TestBranchReflogMessagesAreClassifiedAsTheChangesTheyRecord()
    {
        await repo.CommitFileAsync("a.txt", "a\n", "Initial");
        await repo.AddOriginAsync();
        await repo.GitAsync("push -u origin main");
        await repo.CommitFileAsync("b.txt", "b\n", "Second");
        await repo.GitAsync("commit --amend -m Amended");
        await repo.GitAsync("checkout -b feature");
        await repo.CommitFileAsync("f.txt", "f\n", "Feature");
        await repo.GitAsync("checkout main");
        await repo.GitAsync("merge --no-ff -m \"Merge branch 'feature'\" feature");
        await repo.GitAsync("reset --hard HEAD~1");
        await repo.GitAsync("merge feature");
        var third = await repo.CommitFileAsync("c.txt", "c\n", "Third");
        await repo.GitAsync("revert --no-edit HEAD");
        await repo.GitAsync("checkout -b pick main~3");
        await repo.CommitFileAsync("p.txt", "p\n", "Picked");
        await repo.GitAsync("checkout main");
        await repo.GitAsync("cherry-pick pick");
        await repo.GitAsync($"reset --hard {third}");
        await repo.GitAsync("checkout feature");
        await repo.GitAsync("rebase main");
        await repo.GitAsync("checkout main");
        await repo.GitAsync("push");
        await repo.GitAsync("reset --hard HEAD~1");
        await repo.GitAsync("pull");
        await repo.GitAsync("push origin feature");
        await repo.GitAsync("branch -f feature feature~1");
        await repo.GitAsync("fetch origin feature:feature");

        var reflogs = ReflogSteps.BranchReflogs(Value(await repo.Git.GetReflogAsync(repo.Path)));
        StepKind[] Kinds(string branch) => reflogs[branch].Select(e => ReflogSteps.KindOf(e.Message).Kind).ToArray();

        CollectionAssert.AreEqual(
            new[]
            {
                StepKind.Pull,
                StepKind.Uncommit,
                StepKind.Reset,
                StepKind.CherryPick,
                StepKind.Revert,
                StepKind.Commit,
                StepKind.Merge,
                StepKind.Uncommit,
                StepKind.Merge,
                StepKind.Amend,
                StepKind.Commit,
                StepKind.Commit,
            },
            Kinds("main"),
            string.Join("\n", reflogs["main"].Select(e => e.Message))
        );
        CollectionAssert.AreEqual(
            new[] { StepKind.Pull, StepKind.Reset, StepKind.Rebase, StepKind.Commit, StepKind.Created },
            Kinds("feature"),
            string.Join("\n", reflogs["feature"].Select(e => e.Message))
        );
    }

    [TestMethod]
    public async Task TestRootPathIsFoundFromASubFolder()
    {
        var subFolder = Path.Join(repo.Path, "sub", "folder");
        Directory.CreateDirectory(subFolder);
        await repo.CommitFileAsync("file.txt", "text\n", "Initial");

        Assert.AreEqual(repo.Path, Value(repo.Git.RootPath(subFolder)));
    }

    // A repository has no commit-graph file until 'git gc' writes one, and then it has, for a linked
    // worktree too, whose objects are the common dir's
    [TestMethod]
    public async Task TestCommitGraphIsWrittenWhereThereIsNone()
    {
        await repo.CommitFileAsync("file.txt", "text\n", "Initial");
        var worktree = await repo.AddWorktreeAsync("dev");
        Assert.IsFalse(repo.Git.HasCommitGraph(repo.Path));

        AssertOk(await repo.Git.WriteCommitGraphAsync(repo.Path));

        Assert.IsTrue(repo.Git.HasCommitGraph(repo.Path));
        Assert.IsTrue(repo.Git.HasCommitGraph(worktree), "The linked worktree's objects are the same");
    }

    // A linked worktree has a '.git' file rather than a folder, and is a root of its own
    [TestMethod]
    public async Task TestRootPathIsFoundFromInsideALinkedWorktree()
    {
        await repo.CommitFileAsync("file.txt", "text\n", "Initial");
        var worktree = await repo.AddWorktreeAsync("dev");
        var subFolder = Path.Join(worktree, "sub");
        Directory.CreateDirectory(subFolder);

        Assert.AreEqual(worktree, Value(repo.Git.RootPath(subFolder)));
        Assert.AreEqual(repo.Path, Value(repo.Git.RootPath(repo.Path)), "The main worktree is unchanged");
    }

    // The worktree round trip, and the one thing canned output cannot pin: that git marks the
    // branch a worktree holds with '+' — seen from the main worktree and from the linked one
    [TestMethod]
    public async Task TestWorktreeAddListAndRemoveRoundTrip()
    {
        await repo.CommitFileAsync("file.txt", "text\n", "Initial");
        var path = repo.WorktreePath("dev");

        AssertOk(await repo.Git.AddWorktreeAsync(path, "dev", true, "main", repo.Path));
        repo.TrackFolder(path);

        var worktrees = Value(await repo.Git.GetWorktreesAsync(repo.Path));
        Assert.AreEqual(2, worktrees.Count);
        Assert.IsTrue(worktrees[0].IsMain);
        Assert.AreEqual(repo.Path, worktrees[0].Path);
        Assert.AreEqual("main", worktrees[0].Branch);
        Assert.IsFalse(worktrees[1].IsMain);
        Assert.AreEqual(path, worktrees[1].Path);
        Assert.AreEqual("dev", worktrees[1].Branch);
        Assert.AreEqual(await repo.HeadIdAsync(), worktrees[1].HeadId);
        Assert.IsFalse(worktrees[1].IsLocked);
        Assert.IsFalse(worktrees[1].IsPrunable);

        var fromMain = Value(await repo.Git.GetBranchesAsync(repo.Path));
        Assert.IsTrue(fromMain.First(b => b.Name == "dev").IsCheckedOutElsewhere);
        Assert.IsFalse(fromMain.First(b => b.Name == "main").IsCheckedOutElsewhere);
        var fromWorktree = Value(await repo.Git.GetBranchesAsync(path));
        Assert.IsTrue(fromWorktree.First(b => b.Name == "main").IsCheckedOutElsewhere);
        Assert.IsTrue(fromWorktree.First(b => b.Name == "dev").IsCurrent);

        // Uncommitted changes in the worktree: refused unless forced
        File.WriteAllText(Path.Join(path, "new.txt"), "text\n");
        var e = AssertError(await repo.Git.RemoveWorktreeAsync(path, false, repo.Path));
        StringAssert.Contains(e.Message, "--force");
        AssertOk(await repo.Git.RemoveWorktreeAsync(path, true, repo.Path));

        Assert.AreEqual(1, Value(await repo.Git.GetWorktreesAsync(repo.Path)).Count);
        Assert.IsFalse(Directory.Exists(path));
        Assert.IsFalse(
            Value(await repo.Git.GetBranchesAsync(repo.Path)).First(b => b.Name == "dev").IsCheckedOutElsewhere
        );
    }

    // The other worktrees are read with '--no-optional-locks', which neither takes the index lock
    // a commit run there would fail on, nor rewrites the index. The plain status does neither either,
    // since every git gmd runs has GIT_OPTIONAL_LOCKS=0 (Cmd), though it would write it once a tracked
    // file's stat data is stale: the status read in the background held the lock while the user's
    // 'rebase --continue' needed it.
    [TestMethod]
    public async Task TestStatusLeavesTheIndexAlone()
    {
        await repo.CommitFileAsync("file.txt", "text\n", "Initial");
        var path = repo.WorktreePath("dev");
        AssertOk(await repo.Git.AddWorktreeAsync(path, "dev", true, "main", repo.Path));
        repo.TrackFolder(path);

        // Same content, different stat data: a refresh finds the file unchanged and writes the
        // new stat data back to the index, unless told not to
        var file = Path.Join(path, "file.txt");
        File.SetLastWriteTimeUtc(file, File.GetLastWriteTimeUtc(file).AddMinutes(-1));
        var index = Path.Join(Value(GitDir.Resolve(path)).GitDirPath, "index");
        var before = File.ReadAllBytes(index);

        var status = Value(await repo.Git.GetStatusWithoutLocksAsync(path));
        Assert.AreEqual(0, status.Modified);
        CollectionAssert.AreEqual(before, File.ReadAllBytes(index), "The lock-free read wrote the index");

        Value(await repo.Git.GetStatusAsync(path));
        CollectionAssert.AreEqual(before, File.ReadAllBytes(index), "The plain status wrote the index");

        // The control: git started without gmd's Cmd, so with optional locks, does write it
        Proc.Ok("git", ["status", "--porcelain"], path);
        CollectionAssert.AreNotEqual(before, File.ReadAllBytes(index), "git did not write the index");
    }

    // A worktree whose folder was deleted by hand is still registered, as prunable, until pruned
    [TestMethod]
    public async Task TestWorktreeWithAMissingFolderIsPrunable()
    {
        await repo.CommitFileAsync("file.txt", "text\n", "Initial");
        var path = await repo.AddWorktreeAsync("dev");
        Directory.Delete(path, true);

        var worktrees = Value(await repo.Git.GetWorktreesAsync(repo.Path));
        Assert.AreEqual(2, worktrees.Count);
        Assert.IsTrue(worktrees[1].IsPrunable);
        Assert.AreNotEqual("", worktrees[1].PruneReason);

        AssertOk(await repo.Git.PruneWorktreesAsync(repo.Path));

        Assert.AreEqual(1, Value(await repo.Git.GetWorktreesAsync(repo.Path)).Count);
    }

    [TestMethod]
    public async Task TestIgnoredWorktreeFolders()
    {
        await repo.CommitFileAsync("file.txt", "text\n", "Initial");
        var folders = new[] { ".claude/worktrees", ".worktrees" };

        Assert.AreEqual(0, Value(await repo.Git.GetIgnoredPathsAsync(folders, repo.Path)).Count);

        repo.WriteFile(".gitignore", ".worktrees/\n");

        CollectionAssert.AreEqual(
            new[] { ".worktrees" },
            Value(await repo.Git.GetIgnoredPathsAsync(folders, repo.Path)).ToArray()
        );
    }

    [TestMethod]
    public async Task TestLogRoundTrip()
    {
        var c1 = await repo.CommitFileAsync("file.txt", "one\n", "First");
        var c2 = await repo.CommitFileAsync("file.txt", "two\n", "Second");

        var log = Value(await repo.Git.GetLogAsync(100, repo.Path));

        // Newest first, i.e. the order 'git log --date-order' returns
        Assert.AreEqual(2, log.Count);
        Assert.AreEqual("Second", log[0].Subject);
        Assert.AreEqual("First", log[1].Subject);

        Assert.AreEqual(c2, log[0].Id);
        Assert.AreEqual(c2.Sid(), log[0].Sid);
        CollectionAssert.AreEqual(new[] { c1 }, log[0].ParentIds);
        CollectionAssert.AreEqual(Array.Empty<string>(), log[1].ParentIds, "The first commit is a root commit");

        // The subject is the first line of the message, both come from the same '%B'
        Assert.AreEqual("Second", log[0].Message);
        Assert.AreEqual("Test User", log[0].Author);

        // Times are parsed from '%ai'/'%ci' into local time, so they are within minutes of now
        Assert.IsTrue(
            (DateTime.Now - log[0].AuthorTime).Duration() < TimeSpan.FromMinutes(10),
            $"Author time {log[0].AuthorTime} is not close to now"
        );
        Assert.AreEqual(log[0].AuthorTime, log[0].CommitTime);
    }

    // An author's name can have a '|' in it, which the log's fields were separated by, so the
    // fields after it moved one along: the rest of the name taken for the parents, and the parents
    // put in front of the message
    [TestMethod]
    public async Task TestLogOfAnAuthorWithABarInTheName()
    {
        var c1 = await repo.CommitFileAsync("file.txt", "one\n", "First");
        repo.WriteFile("file.txt", "two\n");
        await repo.GitAsync("-c \"user.name=Jane Doe | Acme\" commit -am Second");
        var c2 = await repo.HeadIdAsync();

        var log = Value(await repo.Git.GetLogAsync(100, repo.Path));

        Assert.AreEqual(c2, log[0].Id);
        Assert.AreEqual("Jane Doe | Acme", log[0].Author);
        CollectionAssert.AreEqual(new[] { c1 }, log[0].ParentIds);
        Assert.AreEqual("Second", log[0].Message);
    }

    [TestMethod]
    public async Task TestLogMaxCount()
    {
        await repo.CommitFileAsync("file.txt", "one\n", "First");
        await repo.CommitFileAsync("file.txt", "two\n", "Second");
        await repo.CommitFileAsync("file.txt", "three\n", "Third");

        var log = Value(await repo.Git.GetLogAsync(2, repo.Path));

        Assert.AreEqual(2, log.Count);
        Assert.AreEqual("Third", log[0].Subject);
    }

    // A range from the root commit is every change of the commits in it, git's error for the root's
    // missing parent being what tells that it is one
    [TestMethod]
    public async Task TestDiffRangeFromTheRootCommit()
    {
        var c1 = await repo.CommitFileAsync("a.txt", "one\n", "First");
        var c2 = await repo.CommitFileAsync("b.txt", "two\n", "Second");

        var diff = Value(await repo.Git.GetDiffRangeAsync(c1, c2, "Range", 3, repo.Path));

        CollectionAssert.AreEquivalent(new[] { "a.txt", "b.txt" }, diff.FileDiffs.Select(f => f.PathAfter).ToArray());
    }

    // The files of a commit as git lists them: the first commit's against nothing, a rename with its
    // old path, a binary file with no counts, and a merge's against its first parent, as its diff is
    [TestMethod]
    public async Task TestChangedFiles()
    {
        var c1 = await repo.CommitFileAsync("a.txt", "one\ntwo\nthree\n", "First");
        await repo.GitAsync("mv a.txt b.txt");
        repo.WriteFile("b.txt", "one\ntwo\nthree\nfour\n");
        File.WriteAllBytes(System.IO.Path.Join(repo.Path, "bin.dat"), [0, 1, 2]);
        var c2 = await repo.CommitAsync("Second");
        await repo.GitAsync("checkout -q -b dev");
        await repo.CommitFileAsync("dev.txt", "dev\n", "Dev");
        await repo.GitAsync("checkout -q main");
        await repo.CommitFileAsync("main.txt", "main\n", "Main");
        await repo.GitAsync("merge -q --no-ff -m Merge dev");
        var merge = await repo.HeadIdAsync();

        CollectionAssert.AreEqual(
            new[] { new ChangedFile('A', "a.txt", "", 3, 0, false) },
            Value(await repo.Git.GetChangedFilesAsync(c1, repo.Path)).ToArray()
        );
        CollectionAssert.AreEqual(
            new[]
            {
                new ChangedFile('R', "b.txt", "a.txt", 1, 0, false),
                new ChangedFile('A', "bin.dat", "", 0, 0, true),
            },
            Value(await repo.Git.GetChangedFilesAsync(c2, repo.Path)).ToArray()
        );
        CollectionAssert.AreEqual(
            new[] { new ChangedFile('A', "dev.txt", "", 1, 0, false) },
            Value(await repo.Git.GetChangedFilesAsync(merge, repo.Path)).ToArray()
        );
    }

    [TestMethod]
    public async Task TestBranchesRoundTrip()
    {
        var c1 = await repo.CommitFileAsync("file.txt", "one\n", "Initial");
        Ok(await repo.Git.CreateBranchAsync("dev", true, repo.Path));
        var d1 = await repo.CommitFileAsync("dev.txt", "dev\n", "Dev work");

        var branches = Value(await repo.Git.GetBranchesAsync(repo.Path));

        Assert.AreEqual("dev, main", string.Join(", ", branches.Select(b => b.Name)));

        var dev = branches.First(b => b.Name == "dev");
        Assert.AreEqual(d1, dev.TipID);
        Assert.IsTrue(dev.IsCurrent);
        Assert.IsFalse(dev.IsRemote);
        Assert.IsFalse(dev.IsDetached);
        Assert.AreEqual("", dev.RemoteName, "No remote, so no branch is tracking one");

        var main = branches.First(b => b.Name == "main");
        Assert.AreEqual(c1, main.TipID);
        Assert.IsFalse(main.IsCurrent);
    }

    // Renaming a branch the user is not on leaves them where they are, which is the reason gmd
    // renames with 'git branch -m' rather than creating a branch and deleting the old one
    [TestMethod]
    public async Task TestRenameBranchLeavesTheCurrentBranchAlone()
    {
        var c1 = await repo.CommitFileAsync("file.txt", "one\n", "Initial");
        Ok(await repo.Git.CreateBranchAsync("dev", false, repo.Path));

        Ok(await repo.Git.RenameBranchAsync("dev", "dev2", repo.Path));

        var branches = Value(await repo.Git.GetBranchesAsync(repo.Path));
        Assert.AreEqual("dev2, main", string.Join(", ", branches.Select(b => b.Name)));
        Assert.AreEqual(c1, branches.First(b => b.Name == "dev2").TipID, "The branch still points at its commit");
        Assert.IsTrue(branches.First(b => b.Name == "main").IsCurrent, "Still on the branch we were on");
    }

    // Git moves HEAD along when the renamed branch is the current one, so no checkout is needed
    [TestMethod]
    public async Task TestRenameCurrentBranchMovesHead()
    {
        await repo.CommitFileAsync("file.txt", "one\n", "Initial");

        Ok(await repo.Git.RenameBranchAsync("main", "main2", repo.Path));

        Assert.AreEqual("main2", await repo.GitAsync("rev-parse --abbrev-ref HEAD"));
        var branches = Value(await repo.Git.GetBranchesAsync(repo.Path));
        Assert.IsTrue(branches.First(b => b.Name == "main2").IsCurrent);
    }

    // Renaming the remote half is a push of the new name followed by a delete of the old one, and
    // the push is also the repair: 'git branch -m' renames the branch but leaves it tracking the
    // old remote branch, and PushBranchAsync pushes an explicit refspec with --set-upstream, which
    // is what moves the tracking on to the new remote branch. Without that a later pull or push of
    // the renamed branch would still go to the old name.
    [TestMethod]
    public async Task TestRenameBranchAndItsRemoteBranch()
    {
        await repo.CommitFileAsync("file.txt", "one\n", "Initial");
        await repo.AddOriginAsync();
        Ok(await repo.Git.CreateBranchAsync("dev", true, repo.Path));
        Ok(await repo.Git.PushBranchAsync("dev", repo.Path));

        Ok(await repo.Git.RenameBranchAsync("dev", "dev2", repo.Path));
        StringAssert.Contains(
            await repo.GitAsync("branch -vv --no-color"),
            "[origin/dev]",
            "The rename alone leaves the branch tracking the old remote branch"
        );

        Ok(await repo.Git.PushBranchAsync("dev2", repo.Path));
        Ok(await repo.Git.DeleteRemoteBranchAsync("dev", repo.Path));

        var branches = Value(await repo.Git.GetBranchesAsync(repo.Path));
        Assert.AreEqual("dev2, main, origin/dev2", string.Join(", ", branches.Select(b => b.Name).Order()));
        Assert.AreEqual("origin/dev2", branches.First(b => b.Name == "dev2").RemoteName, "Tracks the new name");
    }

    // '-m' and not '-M', so an existing branch is never silently overwritten
    [TestMethod]
    public async Task TestRenameToAnExistingBranchNameFails()
    {
        await repo.CommitFileAsync("file.txt", "one\n", "Initial");
        Ok(await repo.Git.CreateBranchAsync("dev", false, repo.Path));

        var result = await repo.Git.RenameBranchAsync("dev", "main", repo.Path);

        AssertError(result, "Expected the rename to be refused");
        var branches = Value(await repo.Git.GetBranchesAsync(repo.Path));
        Assert.AreEqual("dev, main", string.Join(", ", branches.Select(b => b.Name)));
    }

    [TestMethod]
    public async Task TestDetachedHead()
    {
        var c1 = await repo.CommitFileAsync("file.txt", "one\n", "First");
        await repo.CommitFileAsync("file.txt", "two\n", "Second");
        Ok(await repo.Git.CheckoutAsync(c1, repo.Path));

        var branches = Value(await repo.Git.GetBranchesAsync(repo.Path));

        // Git writes '(HEAD detached at <ref>)', which all become the one DETACHED branch
        var detached = branches.First(b => b.IsDetached);
        Assert.AreEqual("DETACHED", detached.Name);
        Assert.AreEqual(c1, detached.TipID);
        Assert.IsTrue(detached.IsCurrent);
        Assert.IsFalse(branches.First(b => b.Name == "main").IsCurrent);
    }

    // Ahead/behind are read from the '[origin/main: ahead 1, behind 1]' part of 'git branch -vv',
    // which needs a real remote to be written at all
    [TestMethod]
    public async Task TestAheadBehindOfATrackingBranch()
    {
        var c1 = await repo.CommitFileAsync("file.txt", "one\n", "First");
        await repo.AddOriginAsync();
        Ok(await repo.Git.PushBranchAsync("main", repo.Path));

        var branches = Value(await repo.Git.GetBranchesAsync(repo.Path));
        Assert.AreEqual("main, origin/main", string.Join(", ", branches.Select(b => b.Name)));

        var main = branches.First(b => b.Name == "main");
        Assert.AreEqual("origin/main", main.RemoteName, "Pushing with --set-upstream makes main track origin/main");
        Assert.AreEqual(0, main.AheadCount);
        Assert.AreEqual(0, main.BehindCount);

        var origin = branches.First(b => b.Name == "origin/main");
        Assert.IsTrue(origin.IsRemote);
        Assert.AreEqual("", origin.RemoteName);
        Assert.AreEqual(main.TipID, origin.TipID);

        // Push a commit and then drop it locally, so the local branch is behind its remote
        await repo.CommitFileAsync("file.txt", "two\n", "Second");
        Ok(await repo.Git.PushBranchAsync("main", repo.Path));
        await repo.GitAsync($"reset --hard {c1}");

        main = Value(await repo.Git.GetBranchesAsync(repo.Path)).First(b => b.Name == "main");
        Assert.AreEqual(0, main.AheadCount);
        Assert.AreEqual(1, main.BehindCount);

        // A local commit on top makes the pair diverged, i.e. both ahead and behind
        await repo.CommitFileAsync("file.txt", "three\n", "Third");

        branches = Value(await repo.Git.GetBranchesAsync(repo.Path));
        main = branches.First(b => b.Name == "main");
        Assert.AreEqual(1, main.AheadCount);
        Assert.AreEqual(1, main.BehindCount);
        Assert.AreNotEqual(main.TipID, branches.First(b => b.Name == "origin/main").TipID);
    }

    // That a fetch moves the remote-tracking branches at all. It stopped doing so when the tag
    // mirror below was put on the command line: git then fetches only what the command line names
    // and ignores remote.origin.fetch, so tags were fetched and origin/* never moved — and every
    // canned test still passed, since a canned test can only pin the command line. This is the
    // canary for that: the remote moves and origin/main has to follow, and a branch deleted on the
    // remote has to go, which is what --prune is there for.
    [TestMethod]
    public async Task TestFetchMovesAndPrunesRemoteBranches()
    {
        async Task<string> BranchNames() =>
            string.Join(", ", Value(await repo.Git.GetBranchesAsync(repo.Path)).Select(b => b.Name));

        var c1 = await repo.CommitFileAsync("file.txt", "one\n", "First");
        await repo.AddOriginAsync();
        Ok(await repo.Git.PushBranchAsync("main", repo.Path));
        Ok(await repo.Git.CreateBranchAsync("feature", false, repo.Path));
        Ok(await repo.Git.PushBranchAsync("feature", repo.Path));

        // Someone else pushes a commit to main and deletes feature. It is done from here, so the
        // remote-tracking refs are then put back to what they were, since a push moves them just as
        // a fetch would, and the fetch under test is what has to catch up with the remote.
        var c2 = await repo.CommitFileAsync("file.txt", "two\n", "Second");
        Ok(await repo.Git.PushBranchAsync("main", repo.Path));
        Ok(await repo.Git.DeleteRemoteBranchAsync("feature", repo.Path));
        await repo.GitAsync($"update-ref refs/remotes/origin/main {c1}");
        await repo.GitAsync($"update-ref refs/remotes/origin/feature {c1}");
        Assert.AreEqual(
            "feature, main, origin/feature, origin/main",
            await BranchNames(),
            "The remote has moved on, and this repo has not noticed yet"
        );

        Ok(await repo.Git.FetchAsync(repo.Path));

        Assert.AreEqual("feature, main, origin/main", await BranchNames(), "origin/feature was deleted on the remote");
        var originMain = Value(await repo.Git.GetBranchesAsync(repo.Path)).First(b => b.Name == "origin/main");
        Assert.AreEqual(c2, originMain.TipID, "origin/main follows the remote");
    }

    // What a fetch does to tags, which is the one thing here that cannot be tested with canned
    // output: it is git that decides what --prune removes from the tracking namespace, and the
    // whole mechanism rests on that. gmd used to fetch with --prune-tags, which deletes every local
    // tag the remote does not have — including tags that had never been pushed, silently and on
    // merely opening a repo. Both halves are asserted here, since dropping the prune altogether
    // would pass the first half and fail the second.
    [TestMethod]
    public async Task TestFetchDeletesTagsTheRemoteDeletedAndKeepsUnpushedOnes()
    {
        await repo.CommitFileAsync("file.txt", "one\n", "First");
        await repo.AddOriginAsync();
        Ok(await repo.Git.PushBranchAsync("main", repo.Path));

        Ok(await repo.Git.AddTagAsync("v1.0", "HEAD", repo.Path));
        Ok(await repo.Git.AddAnnotatedTagAsync("v2.0", "Released", "HEAD", repo.Path));
        Ok(await repo.Git.PushTagAsync("v1.0", repo.Path));
        Ok(await repo.Git.PushTagAsync("v2.0", repo.Path));

        // The first fetch is what observes them, i.e. fills in the tracking namespace
        Ok(await repo.Git.FetchAsync(repo.Path));
        Assert.AreEqual("v1.0, v2.0", await TagNames(), "Nothing is pruned before anything is observed");

        // Someone else deletes one of them, and a third tag is created locally and never pushed
        Ok(await repo.Git.DeleteRemoteTagAsync("v1.0", repo.Path));
        Ok(await repo.Git.AddTagAsync("local-only", "HEAD", repo.Path));

        Ok(await repo.Git.FetchAsync(repo.Path));

        Assert.AreEqual(
            "local-only, v2.0",
            await TagNames(),
            "v1.0 was deleted on the remote, local-only never pushed"
        );
    }

    // A tag that has been moved locally since it was last seen on the remote is a local tag again,
    // so deleting it on the remote must not take the local one with it
    [TestMethod]
    public async Task TestFetchKeepsATagThatWasRetaggedLocally()
    {
        var c1 = await repo.CommitFileAsync("file.txt", "one\n", "First");
        await repo.AddOriginAsync();
        Ok(await repo.Git.PushBranchAsync("main", repo.Path));
        Ok(await repo.Git.AddTagAsync("v1.0", c1, repo.Path));
        Ok(await repo.Git.PushTagAsync("v1.0", repo.Path));
        Ok(await repo.Git.FetchAsync(repo.Path));

        var c2 = await repo.CommitFileAsync("file.txt", "two\n", "Second");
        await repo.GitAsync($"tag -f v1.0 {c2}");
        Ok(await repo.Git.DeleteRemoteTagAsync("v1.0", repo.Path));

        Ok(await repo.Git.FetchAsync(repo.Path));

        Assert.AreEqual("v1.0", await TagNames());
        Assert.AreEqual(c2, (await repo.GitAsync("rev-parse refs/tags/v1.0")).Trim());
    }

    // The tags git reports, sorted
    async Task<string> TagNames()
    {
        var tags = Value(await repo.Git.GetTagsAsync(repo.Path));
        return string.Join(", ", tags.Select(t => t.Name).Order());
    }

    // Each tag once, on its commit: git lists an annotated tag a second time, on its own object,
    // which is no commit. No tags at all is no failure.
    [TestMethod]
    public async Task TestTagsAreOnTheirCommits()
    {
        var c1 = await repo.CommitFileAsync("file.txt", "one\n", "First");
        Assert.AreEqual(0, Value(await repo.Git.GetTagsAsync(repo.Path)).Count);

        Ok(await repo.Git.AddTagAsync("light", c1, repo.Path));
        Ok(await repo.Git.AddAnnotatedTagAsync("annotated", "A message", c1, repo.Path));

        var tags = Value(await repo.Git.GetTagsAsync(repo.Path));
        Assert.AreEqual(
            $"annotated {c1}, light {c1}",
            string.Join(", ", tags.Select(t => $"{t.Name} {t.CommitId}").Order())
        );
    }

    [TestMethod]
    public async Task TestStatusRoundTrip()
    {
        await repo.CommitFileAsync("mod.txt", "one\n", "First");
        await repo.CommitFileAsync("del.txt", "two\n", "Second");

        var status = Value(await repo.Git.GetStatusAsync(repo.Path));
        Assert.AreEqual("M:0,A:0,D:0,C:0,R:0", status.ToString(), "A just committed repo is clean");
        Assert.IsFalse(status.IsMerging);

        repo.WriteFile("mod.txt", "one\nchanged\n");
        repo.DeleteFile("del.txt");
        repo.WriteFile("new.txt", "new\n");

        status = Value(await repo.Git.GetStatusAsync(repo.Path));

        Assert.AreEqual("M:1,A:1,D:1,C:0,R:0", status.ToString());
        CollectionAssert.AreEqual(new[] { "mod.txt" }, status.ModifiedFiles);
        CollectionAssert.AreEqual(new[] { "new.txt" }, status.AddedFiles, "An untracked file is an added file");
        CollectionAssert.AreEqual(new[] { "del.txt" }, status.DeletedFiles);
    }

    [TestMethod]
    public async Task TestMergeRoundTrip()
    {
        await repo.CommitFileAsync("file.txt", "one\n", "Initial");
        Ok(await repo.Git.CreateBranchAsync("dev", true, repo.Path));
        var d1 = await repo.CommitFileAsync("dev.txt", "dev\n", "Dev work");
        Ok(await repo.Git.CheckoutAsync("main", repo.Path));
        var c2 = await repo.CommitFileAsync("main.txt", "main\n", "Main work");

        // Merge is '--no-ff --no-commit', so the merge is left staged for the user to commit
        Ok(await repo.Git.MergeBranchAsync("dev", repo.Path));

        var status = Value(await repo.Git.GetStatusAsync(repo.Path));
        Assert.IsTrue(status.IsMerging, "Read from .git/MERGE_HEAD and .git/MERGE_MSG");
        Assert.AreEqual("Merge branch 'dev'", status.MergeMessage);
        Assert.AreEqual(d1, status.MergeHeadId);

        // The merged in file is staged as an add, and is counted as one. It used to be counted as
        // modified, since the status parser trimmed away the column that says staged.
        Assert.AreEqual("M:0,A:1,D:0,C:0,R:0", status.ToString());
        CollectionAssert.AreEqual(new[] { "dev.txt" }, status.AddedFiles);

        // Committing the merge is what the commit dialog does with the merge message prefilled
        var mergeId = await repo.CommitAsync(status.MergeMessage);

        var log = Value(await repo.Git.GetLogAsync(100, repo.Path));
        Assert.AreEqual(mergeId, log[0].Id);
        Assert.AreEqual("Merge branch 'dev'", log[0].Subject);
        CollectionAssert.AreEqual(new[] { c2, d1 }, log[0].ParentIds, "Merged into first, merged from second");

        // The branch name of a merged in branch is only recorded in the merge subject, so the
        // subject git writes has to stay one that BranchNameService can read
        var fromInto = new BranchNameService().ParseSubject(log[0].Subject);
        Assert.AreEqual("dev", fromInto.From);
        Assert.AreEqual("", fromInto.Into, "Git omits 'into <branch>' when merging into 'main' or 'master'");
    }

    // The form gmd's inference relies on most: a merge into anything but 'main'/'master' names
    // both branches, which is the only record of which branch the merge commit itself is on
    [TestMethod]
    public async Task TestMergeIntoANonDefaultBranchNamesBothBranches()
    {
        await repo.CommitFileAsync("file.txt", "one\n", "Initial");
        Ok(await repo.Git.CreateBranchAsync("feature", true, repo.Path));
        await repo.CommitFileAsync("feature.txt", "feature\n", "Feature work");
        Ok(await repo.Git.CreateBranchAsync("dev", true, repo.Path));
        await repo.CommitFileAsync("dev.txt", "dev\n", "Dev work");
        Ok(await repo.Git.CheckoutAsync("feature", repo.Path));
        Ok(await repo.Git.MergeBranchAsync("dev", repo.Path));

        var status = Value(await repo.Git.GetStatusAsync(repo.Path));
        Assert.AreEqual("Merge branch 'dev' into feature", status.MergeMessage);

        var fromInto = new BranchNameService().ParseSubject(status.MergeMessage);
        Assert.AreEqual("dev", fromInto.From);
        Assert.AreEqual("feature", fromInto.Into);
    }

    [TestMethod]
    public async Task TestMergeWithConflicts()
    {
        await repo.CommitFileAsync("file.txt", "one\n", "Initial");
        Ok(await repo.Git.CreateBranchAsync("dev", true, repo.Path));
        var d1 = await repo.CommitFileAsync("file.txt", "dev\n", "Dev work");
        Ok(await repo.Git.CheckoutAsync("main", repo.Path));
        await repo.CommitFileAsync("file.txt", "main\n", "Main work");

        var result = await repo.Git.MergeBranchAsync("dev", repo.Path);

        var error = AssertError(result, "Both branches changed the same line");
        Assert.IsInstanceOfType<ConflictError>(error);

        var status = Value(await repo.Git.GetStatusAsync(repo.Path));
        Assert.AreEqual("M:0,A:0,D:0,C:1,R:0", status.ToString());
        CollectionAssert.AreEqual(new[] { "file.txt" }, status.ConflictsFiles);
        Assert.IsTrue(status.IsMerging);
        Assert.AreEqual(d1, status.MergeHeadId);

        // The conflict markers git wrote into the file are what the diff view draws as conflicts
        var diff = Value(await repo.Git.GetUncommittedDiffAsync(6, repo.Path));
        var fileDiff = diff.FileDiffs.First(f => f.PathAfter == "file.txt");
        Assert.AreEqual(DiffMode.DiffConflicts, fileDiff.DiffMode);
        Assert.AreEqual(
            "DiffConflictStart, DiffSame, DiffConflictSplit, DiffAdded, DiffConflictEnd",
            string.Join(", ", fileDiff.SectionDiffs[0].LineDiffs.Select(l => l.DiffMode))
        );
    }

    // A diff keeps the '\r' of a line, for the diff view to show a change of line ends alone, which
    // was the same text on both sides when every '\r' was dropped, and a lone '\r' is part of its
    // line, which the line reader took for a line break, splitting the line and losing its rest
    [TestMethod]
    public async Task TestADiffKeepsTheCarriageReturnsOfItsLines()
    {
        await repo.GitAsync("config core.autocrlf false");
        await repo.CommitFileAsync("crlf.txt", "one\ntwo\n", "Initial");
        await repo.CommitFileAsync("lone.txt", "alpha\nbeta\n", "Lone");
        repo.WriteFile("crlf.txt", "one\r\ntwo\r\n");
        repo.WriteFile("lone.txt", "alpha\nbe\rta\n");

        var diff = Value(await repo.Git.GetUncommittedDiffAsync(6, repo.Path));

        var crlf = diff.FileDiffs.First(f => f.PathAfter == "crlf.txt").SectionDiffs[0].LineDiffs;
        Assert.AreEqual(
            "DiffRemoved one, DiffRemoved two, DiffAdded one\r, DiffAdded two\r",
            string.Join(", ", crlf.Select(l => $"{l.DiffMode} {l.Line}"))
        );
        var lone = diff.FileDiffs.First(f => f.PathAfter == "lone.txt").SectionDiffs[0].LineDiffs;
        Assert.AreEqual(
            "DiffSame alpha, DiffRemoved beta, DiffAdded be\rta",
            string.Join(", ", lone.Select(l => $"{l.DiffMode} {l.Line}"))
        );
    }

    // Sets up 'main' and 'dev' both changing the same line, so anything replaying one onto the
    // other conflicts. Returns the dev commit id.
    async Task<string> TwoBranchesThatConflictAsync()
    {
        await repo.CommitFileAsync("file.txt", "one\n", "Initial");
        Ok(await repo.Git.CreateBranchAsync("dev", true, repo.Path));
        var d1 = await repo.CommitFileAsync("file.txt", "dev\n", "Dev work");
        Ok(await repo.Git.CheckoutAsync("main", repo.Path));
        await repo.CommitFileAsync("file.txt", "main\n", "Main work");
        return d1;
    }

    // The regression test for silent, unrecoverable data loss. A rebase with the --apply backend
    // writes no .git/MERGE_MSG, which is what the merge-in-progress check used to look for, so
    // GetUncommittedDiffAsync ran its 'git add .' — staging the unmerged path with the conflict markers
    // as its content. That resolves the conflict, and the 'git reset' afterwards does not put the
    // stages back: 'git checkout --merge' can no longer recover it, only 'git rebase --abort'.
    //
    // Merely opening the diff view was enough to trigger it.
    [TestMethod]
    public async Task TestDiffDuringAnApplyRebaseKeepsTheConflictUnmerged()
    {
        await TwoBranchesThatConflictAsync();
        Ok(await repo.Git.CheckoutAsync("dev", repo.Path));
        await repo.GitAllowFailAsync("rebase --apply main");

        var before = Value(await repo.Git.GetStatusAsync(repo.Path));
        Assert.AreEqual(GitOperation.Rebase, before.Operation, "The --apply backend is still a rebase");
        Assert.IsFalse(File.Exists(Path.Join(repo.Path, ".git", "MERGE_MSG")), "Which is why it was missed");

        Value(await repo.Git.GetUncommittedDiffAsync(6, repo.Path));

        var unmerged = await repo.GitAsync("ls-files -u");
        Assert.AreNotEqual("", unmerged.Trim(), "The index stages must survive being looked at");
        var after = Value(await repo.Git.GetStatusAsync(repo.Path));
        Assert.AreEqual(1, after.Conflicted, "Still one conflict, not resolved behind the user's back");
    }

    // The same for a merge. The diff used to stage nothing during one, which left out a file the
    // user had added meanwhile; it stages into a copy of the index now, so that file is shown and
    // the conflict is still left as it is.
    [TestMethod]
    public async Task TestDiffDuringAMergeKeepsTheConflictUnmerged()
    {
        await TwoBranchesThatConflictAsync();
        await repo.Git.MergeBranchAsync("dev", repo.Path);
        repo.WriteFile("new.txt", "new\n");

        var diff = Value(await repo.Git.GetUncommittedDiffAsync(6, repo.Path));

        Assert.AreEqual(
            "file.txt DiffConflicts, new.txt DiffAdded",
            string.Join(", ", diff.FileDiffs.Select(f => $"{f.PathAfter} {f.DiffMode}"))
        );
        Assert.AreNotEqual("", (await repo.GitAsync("ls-files -u")).Trim());
        Assert.AreEqual("?? new.txt", (await repo.GitAsync("status --porcelain -- new.txt")).Trim());
    }

    // 'git commit -am' during a conflicted merge succeeds and commits the '<<<<<<<' markers into
    // history — the reason the commit path stages nothing while an operation is in progress
    [TestMethod]
    public async Task TestCommitDuringAMergeDoesNotCommitConflictMarkers()
    {
        await TwoBranchesThatConflictAsync();
        await repo.Git.MergeBranchAsync("dev", repo.Path);

        var headBefore = await repo.HeadIdAsync();

        var result = await repo.Git.CommitAllChangesAsync("Merge branch 'dev'", false, repo.Path);

        var error = AssertError(result, "Git refuses to commit while a path is unmerged");
        StringAssert.Contains(error.Message, "unresolved conflicts");
        Assert.AreEqual(headBefore, await repo.HeadIdAsync(), "No commit was made");
    }

    // Resolving in an external editor and not staging is a real workflow, and it used to work by
    // accident: 'git commit -am' staged the edited file for the user. Now that nothing is staged
    // git refuses, so the message has to say what is missing rather than passing on git's hints.
    [TestMethod]
    public async Task TestCommitAfterAHandResolveSaysWhatIsMissing()
    {
        await TwoBranchesThatConflictAsync();
        await repo.Git.MergeBranchAsync("dev", repo.Path);
        repo.WriteFile("file.txt", "resolved by hand\n");

        var result = await repo.Git.CommitAllChangesAsync("Merge branch 'dev'", false, repo.Path);

        var error = AssertError(result, "The path is still unmerged until it is staged");
        StringAssert.Contains(error.Message, "mark it resolved");
    }

    // ... and once it is staged, which is what 'git mergetool' does for you, the commit goes through
    [TestMethod]
    public async Task TestCommitAfterAStagedResolveSucceeds()
    {
        await TwoBranchesThatConflictAsync();
        await repo.Git.MergeBranchAsync("dev", repo.Path);
        repo.WriteFile("file.txt", "resolved by hand\n");
        await repo.GitAsync("add file.txt");

        Ok(await repo.Git.CommitAllChangesAsync("Merge branch 'dev'", false, repo.Path));

        Assert.AreEqual("Merge branch 'dev'", (await repo.GitAsync("log -1 --pretty=%s")).Trim());
        var status = Value(await repo.Git.GetStatusAsync(repo.Path));
        Assert.AreEqual(GitOperation.None, status.Operation, "The merge is finished");
    }

    // gmd's own cherry-pick is 'cherry-pick --no-commit', and that writes no CHERRY_PICK_HEAD at
    // all — only MERGE_MSG. Reporting a merge is right rather than a shortcoming: with --no-commit
    // there is no cherry-pick sequence to continue or abort ('git cherry-pick --abort' answers
    // "no cherry-pick or revert in progress"), only a conflicted index to resolve and commit.
    [TestMethod]
    public async Task TestOperationOfGmdsOwnCherryPickIsAMerge()
    {
        var d1 = await TwoBranchesThatConflictAsync();
        await repo.GitAllowFailAsync($"cherry-pick --no-commit {d1}");

        var status = Value(await repo.Git.GetStatusAsync(repo.Path));

        Assert.IsFalse(File.Exists(Path.Join(repo.Path, ".git", "CHERRY_PICK_HEAD")));
        Assert.AreEqual(GitOperation.Merge, status.Operation);
        Assert.AreEqual(1, status.Conflicted);
        Assert.AreEqual(ConflictKind.BothModified, status.Conflicts[0].Kind);
        Assert.IsTrue(status.IsFinishedByCommit, "There is no sequence behind it, so a commit finishes it");
    }

    // ... but it also leaves no MERGE_HEAD, so 'merge --abort' cannot undo it — it answers "There
    // is no merge to abort (MERGE_HEAD missing)". Abort therefore has to reset instead, which is
    // what this proves against real git: aborting gmd's own cherry pick used to be the one abort
    // that failed, and it is the likeliest one to be reached for.
    [TestMethod]
    public async Task TestAbortOfGmdsOwnCherryPickPutsTheFolderBack()
    {
        var d1 = await TwoBranchesThatConflictAsync();
        var head = await repo.HeadIdAsync();
        await repo.GitAllowFailAsync($"cherry-pick --no-commit {d1}");
        Assert.IsFalse(File.Exists(Path.Join(repo.Path, ".git", "MERGE_HEAD")), "Nothing for --abort to attach to");

        Ok(await repo.Git.AbortOperationAsync(repo.Path));

        var status = Value(await repo.Git.GetStatusAsync(repo.Path));
        Assert.AreEqual(GitOperation.None, status.Operation);
        Assert.AreEqual(0, status.Conflicted, "The working folder is clean again");
        Assert.AreEqual(head, await repo.HeadIdAsync());
        Assert.AreEqual("main\n", await File.ReadAllTextAsync(Path.Join(repo.Path, "file.txt")));
    }

    // gmd's own Undo/Revert Commit is 'revert --no-commit', which records REVERT_HEAD *even when it
    // applies cleanly* — so the operation alone cannot say whether anything is left to continue.
    // Taking it to mean "a revert is in progress, continue it" left an ordinary staged revert
    // unable to reach the commit dialog at all.
    [TestMethod]
    public async Task TestGmdsOwnRevertIsFinishedByCommitting()
    {
        await repo.CommitFileAsync("file.txt", "one\n", "Initial");
        var second = await repo.CommitFileAsync("file.txt", "two\n", "Second");
        await repo.GitAsync($"revert --no-commit {second}");

        var status = Value(await repo.Git.GetStatusAsync(repo.Path));

        Assert.IsTrue(File.Exists(Path.Join(repo.Path, ".git", "REVERT_HEAD")), "Written even with no conflict");
        Assert.AreEqual(GitOperation.Revert, status.Operation);
        Assert.AreEqual(0, status.Conflicted);
        Assert.IsTrue(status.IsFinishedByCommit, "so gmd's commit dialog is what finishes it");
    }

    // The other side of that: a revert of several commits really does have to be continued, since a
    // commit would make the one git stopped on and leave the rest unapplied. Git writes a sequencer
    // todo only for that form, which is the fact the two are told apart by.
    [TestMethod]
    public async Task TestARevertOfSeveralCommitsMustBeContinued()
    {
        await repo.CommitFileAsync("a.txt", "one\n", "Initial");
        var second = await repo.CommitFileAsync("a.txt", "two\n", "Second");
        await repo.CommitFileAsync("a.txt", "three\n", "Third");
        var last = await repo.CommitFileAsync("b.txt", "b\n", "Unrelated");

        await repo.GitAllowFailAsync($"revert --no-edit {last} {second}");

        var status = Value(await repo.Git.GetStatusAsync(repo.Path));
        Assert.IsTrue(Directory.Exists(Path.Join(repo.Path, ".git", "sequencer")), "The queue of what is left");
        Assert.AreEqual(GitOperation.Revert, status.Operation);
        Assert.AreEqual(1, status.Conflicted, "Stopped on the second one");
        Assert.IsFalse(status.IsFinishedByCommit);
    }

    // A cherry-pick started outside gmd, which does record a sequence to continue or abort
    [TestMethod]
    public async Task TestOperationIsDetectedForARealCherryPick()
    {
        var d1 = await TwoBranchesThatConflictAsync();
        await repo.GitAllowFailAsync($"cherry-pick {d1}");

        var status = Value(await repo.Git.GetStatusAsync(repo.Path));

        Assert.AreEqual(GitOperation.CherryPick, status.Operation);
        Assert.AreEqual(d1, status.MergeHeadId, "Read from CHERRY_PICK_HEAD");
    }

    [TestMethod]
    public async Task TestOperationIsDetectedForARealRebase()
    {
        await TwoBranchesThatConflictAsync();
        Ok(await repo.Git.CheckoutAsync("dev", repo.Path));
        await repo.GitAllowFailAsync("rebase main");

        var status = Value(await repo.Git.GetStatusAsync(repo.Path));

        Assert.AreEqual(GitOperation.Rebase, status.Operation);
        Assert.AreEqual("dev", status.OperationBranchName);
        Assert.AreEqual(1, status.OperationStep);
        Assert.AreEqual(1, status.OperationTotal);
    }

    // The sides of a stopped merge: the branch HEAD is on and its subject, and the subject of the
    // branch merged in, from MERGE_HEAD, and its name, from the merge's message
    [TestMethod]
    public async Task TestTheSidesOfAStoppedMerge()
    {
        await TwoBranchesThatConflictAsync();
        await repo.Git.MergeBranchAsync("dev", repo.Path);

        Assert.AreEqual(
            new ConflictSides("main", "Main work", "Dev work", "dev"),
            Value(await repo.Git.GetConflictSidesAsync(repo.Path))
        );
    }

    // During a rebase HEAD is on no branch, and the other side is the commit being applied, from
    // REBASE_HEAD, named by its short id, as git names it in the markers
    [TestMethod]
    public async Task TestTheSidesOfAStoppedRebase()
    {
        var d1 = await TwoBranchesThatConflictAsync();
        Ok(await repo.Git.CheckoutAsync("dev", repo.Path));
        await repo.GitAllowFailAsync("rebase main");

        var shortId = (await repo.GitAsync($"rev-parse --short {d1}")).Trim();
        Assert.AreEqual(
            new ConflictSides("", "Main work", "Dev work", shortId),
            Value(await repo.Git.GetConflictSidesAsync(repo.Path))
        );
    }

    // A file's conflicts put back, Unresolve, are labelled 'ours' and 'theirs' rather than as the merge
    // labelled them, which is why the sides carry the name git gave the other side
    [TestMethod]
    public async Task TestConflictsPutBackAreLabelledOursAndTheirs()
    {
        await TwoBranchesThatConflictAsync();
        await repo.Git.MergeBranchAsync("dev", repo.Path);
        var merged = Value(await repo.Git.GetConflictFileAsync("file.txt", ConflictKind.BothModified, repo.Path));
        Ok(await repo.Git.MarkResolvedAsync("file.txt", repo.Path));

        Ok(await repo.Git.UnresolveAsync("file.txt", repo.Path));

        var hunk = Value(await repo.Git.GetConflictFileAsync("file.txt", ConflictKind.BothModified, repo.Path)).Hunks[
            0
        ];
        Assert.AreEqual(("HEAD", "dev"), (merged.Hunks[0].OursLabel, merged.Hunks[0].TheirsLabel), "As merged");
        Assert.AreEqual(("ours", "theirs"), (hunk.OursLabel, hunk.TheirsLabel), "As put back");
        Assert.AreEqual("dev", Value(await repo.Git.GetConflictSidesAsync(repo.Path)).TheirsName);
    }

    // A REBASE_HEAD left behind, as git leaves it after a rebase that stopped and was continued,
    // names no side of another operation, here a squash merge, which records no MERGE_HEAD: the
    // merged in side was named by the subject of that old rebase's last commit applied
    [TestMethod]
    public async Task TestARebaseHeadLeftBehindNamesNoSideOfAMerge()
    {
        var d1 = await TwoBranchesThatConflictAsync();
        await File.WriteAllTextAsync(Path.Join(repo.Path, ".git", "REBASE_HEAD"), d1 + "\n");
        await repo.GitAllowFailAsync("merge --squash dev");

        Assert.AreEqual(
            new ConflictSides("main", "Main work", ""),
            Value(await repo.Git.GetConflictSidesAsync(repo.Path))
        );
    }

    // Abort puts the working folder back as it was, from each of the operations gmd can start
    [TestMethod]
    public async Task TestAbortOfAConflictedMerge()
    {
        await TwoBranchesThatConflictAsync();
        var head = await repo.HeadIdAsync();
        await repo.Git.MergeBranchAsync("dev", repo.Path);

        Ok(await repo.Git.AbortOperationAsync(repo.Path));

        var status = Value(await repo.Git.GetStatusAsync(repo.Path));
        Assert.AreEqual(GitOperation.None, status.Operation);
        Assert.AreEqual(0, status.Conflicted, "The working folder is clean again");
        Assert.AreEqual(head, await repo.HeadIdAsync());
    }

    [TestMethod]
    public async Task TestAbortOfAConflictedRebase()
    {
        await TwoBranchesThatConflictAsync();
        Ok(await repo.Git.CheckoutAsync("dev", repo.Path));
        var head = await repo.HeadIdAsync();
        await repo.GitAllowFailAsync("rebase main");

        Ok(await repo.Git.AbortOperationAsync(repo.Path));

        var status = Value(await repo.Git.GetStatusAsync(repo.Path));
        Assert.AreEqual(GitOperation.None, status.Operation);
        Assert.AreEqual(head, await repo.HeadIdAsync(), "Back on the commit it started from");
    }

    [TestMethod]
    public async Task TestAbortOfAConflictedCherryPick()
    {
        var d1 = await TwoBranchesThatConflictAsync();
        await repo.GitAllowFailAsync($"cherry-pick {d1}");

        Ok(await repo.Git.AbortOperationAsync(repo.Path));

        Assert.AreEqual(GitOperation.None, Value(await repo.Git.GetStatusAsync(repo.Path)).Operation);
    }

    // Continuing is what finishes a rebase, and gmd could not do it at all before: 'git commit'
    // makes the commit but leaves the rebase mid flight with its remaining commits unapplied
    [TestMethod]
    public async Task TestContinueFinishesAConflictedRebase()
    {
        await TwoBranchesThatConflictAsync();
        Ok(await repo.Git.CheckoutAsync("dev", repo.Path));
        await repo.GitAllowFailAsync("rebase main");
        repo.WriteFile("file.txt", "resolved\n");
        await repo.GitAsync("add file.txt");

        Ok(await repo.Git.ContinueOperationAsync(repo.Path));

        var status = Value(await repo.Git.GetStatusAsync(repo.Path));
        Assert.AreEqual(GitOperation.None, status.Operation, "The rebase is finished, not left mid flight");
        Assert.AreEqual(0, status.Conflicted);
        Assert.AreEqual("Dev work", (await repo.GitAsync("log -1 --pretty=%s")).Trim());
    }

    // The regression test for a hang, and it has to set a real blocking editor to be worth anything.
    //
    // 'git rebase --continue' opens an editor on the commit message, and GIT_EDITOR takes precedence
    // over core.editor — so passing '-c core.editor=true' looked like it prevented that and did
    // nothing at all for any user who has GIT_EDITOR set, which VS Code does ('code --wait'). gmd
    // owns the terminal, so the editor never appears and the application simply freezes.
    //
    // This was invisible in development because the shell used there happened to have
    // GIT_EDITOR=true already, i.e. the very thing being tested was supplied by the environment.
    [TestMethod]
    public async Task TestContinueDoesNotOpenAnEditorEvenWhenGitEditorIsSet()
    {
        if (OperatingSystem.IsWindows())
            Assert.Inconclusive("The blocking editor this needs is a shell script");

        await TwoBranchesThatConflictAsync();
        Ok(await repo.Git.CheckoutAsync("dev", repo.Path));
        await repo.GitAllowFailAsync("rebase main");
        repo.WriteFile("file.txt", "resolved\n");
        await repo.GitAsync("add file.txt");

        // An editor that never returns, which is what 'vi' or 'code --wait' is to a process with no
        // terminal of its own. Restored afterwards, since it is inherited by every later child.
        var before = Environment.GetEnvironmentVariable("GIT_EDITOR");
        Environment.SetEnvironmentVariable("GIT_EDITOR", BlockingEditor());
        try
        {
            var continued = repo.Git.ContinueOperationAsync(repo.Path);
            var finished = await Task.WhenAny(continued, Task.Delay(TimeSpan.FromSeconds(30)));

            Assert.AreSame(continued, finished, "'rebase --continue' hung waiting for an editor");
            AssertOk(await continued);
        }
        finally
        {
            Environment.SetEnvironmentVariable("GIT_EDITOR", before);
        }

        Assert.AreEqual(GitOperation.None, Value(await repo.Git.GetStatusAsync(repo.Path)).Operation);
    }

    // A command that blocks for longer than the test would wait, written into the repo so it is
    // cleaned up with it
    string BlockingEditor()
    {
        var path = Path.Join(repo.Path, "blocking-editor.sh");
        File.WriteAllText(path, "#!/bin/sh\nexec sleep 300\n");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        return path;
    }

    // The editor '--continue' would otherwise open would hang gmd behind the terminal it owns
    [TestMethod]
    public async Task TestContinueOfACherryPickDoesNotOpenAnEditor()
    {
        var d1 = await TwoBranchesThatConflictAsync();
        await repo.GitAllowFailAsync($"cherry-pick {d1}");
        repo.WriteFile("file.txt", "resolved\n");
        await repo.GitAsync("add file.txt");

        Ok(await repo.Git.ContinueOperationAsync(repo.Path));

        Assert.AreEqual("Dev work", (await repo.GitAsync("log -1 --pretty=%s")).Trim());
    }

    [TestMethod]
    public async Task TestContinueWithConflictsStillUnresolvedSaysWhatIsMissing()
    {
        await TwoBranchesThatConflictAsync();
        Ok(await repo.Git.CheckoutAsync("dev", repo.Path));
        await repo.GitAllowFailAsync("rebase main");

        var result = await repo.Git.ContinueOperationAsync(repo.Path);

        var error = AssertError(result);
        StringAssert.Contains(error.Message, "unresolved conflicts");
    }

    // A rebase over two commits that conflicts twice: continuing gets past the first and stops on
    // the second, which is the operation working rather than failing
    [TestMethod]
    public async Task TestContinueThatStopsOnTheNextCommitSaysSo()
    {
        await repo.CommitFileAsync("file.txt", "a\nb\n", "Initial");
        Ok(await repo.Git.CreateBranchAsync("dev", true, repo.Path));
        await repo.CommitFileAsync("file.txt", "dev1\nb\n", "Dev 1");
        await repo.CommitFileAsync("file.txt", "dev1\ndev2\n", "Dev 2");
        Ok(await repo.Git.CheckoutAsync("main", repo.Path));
        await repo.CommitFileAsync("file.txt", "main1\nmain2\n", "Main work");
        Ok(await repo.Git.CheckoutAsync("dev", repo.Path));
        await repo.GitAllowFailAsync("rebase main");
        repo.WriteFile("file.txt", "r1\nmain2\n");
        await repo.GitAsync("add file.txt");

        var result = await repo.Git.ContinueOperationAsync(repo.Path);

        var error = AssertError(result);
        Assert.IsInstanceOfType<ConflictError>(error);
        var status = Value(await repo.Git.GetStatusAsync(repo.Path));
        Assert.AreEqual(GitOperation.Rebase, status.Operation, "Still rebasing, now on the second commit");
        Assert.AreEqual(2, status.OperationStep);
    }

    // Skipping drops the commit the rebase stopped on and carries on with the rest
    [TestMethod]
    public async Task TestSkipDropsTheCommitTheRebaseStoppedOn()
    {
        await TwoBranchesThatConflictAsync();
        Ok(await repo.Git.CheckoutAsync("dev", repo.Path));
        await repo.GitAllowFailAsync("rebase main");

        Ok(await repo.Git.SkipOperationAsync(repo.Path));

        var status = Value(await repo.Git.GetStatusAsync(repo.Path));
        Assert.AreEqual(GitOperation.None, status.Operation);
        Assert.AreEqual("Main work", (await repo.GitAsync("log -1 --pretty=%s")).Trim(), "'Dev work' was dropped");
    }

    // Marking a file resolved is just 'git add', and git does not look at what it stages — so a
    // file staged with the markers still in it commits '<<<<<<<' into history. Neither git nor the
    // guards on gmd's own staging catch it, because the user staged it deliberately.
    [TestMethod]
    public async Task TestLeftoverMarkersInAFileStagedAsResolvedAreFound()
    {
        await TwoBranchesThatConflictAsync();
        await repo.Git.MergeBranchAsync("dev", repo.Path);
        await repo.GitAsync("add file.txt"); // Marked resolved without removing the markers

        var paths = Value(await repo.Git.GetLeftoverMarkerPathsAsync(repo.Path));

        CollectionAssert.AreEqual(new[] { "file.txt" }, paths.ToArray());
    }

    [TestMethod]
    public async Task TestNoLeftoverMarkersOnceTheFileIsReallyResolved()
    {
        await TwoBranchesThatConflictAsync();
        await repo.Git.MergeBranchAsync("dev", repo.Path);
        repo.WriteFile("file.txt", "resolved\n");
        await repo.GitAsync("add file.txt");

        var paths = Value(await repo.Git.GetLeftoverMarkerPathsAsync(repo.Path));

        Assert.AreEqual(0, paths.Count);
    }

    // 'git diff --cached --check' also reports whitespace problems, and exits non-zero for them
    // too. Trusting the exit code would refuse an ordinary commit over a trailing space.
    [TestMethod]
    public async Task TestTrailingWhitespaceIsNotReportedAsAConflictMarker()
    {
        await repo.CommitFileAsync("file.txt", "one\n", "Initial");
        repo.WriteFile("file.txt", "one\ntwo   \n");
        await repo.GitAsync("add file.txt");

        var paths = Value(await repo.Git.GetLeftoverMarkerPathsAsync(repo.Path));

        Assert.AreEqual(0, paths.Count, "A trailing space must not block a commit");
    }

    // ---- reading and writing a conflicted file ----

    // Makes 'file.txt' conflict, with the given content on each side, and returns the parsed file
    async Task<ConflictFile> ConflictedFileAsync(string baseText, string ourText, string theirText)
    {
        await repo.CommitFileAsync("file.txt", baseText, "Initial");
        Ok(await repo.Git.CreateBranchAsync("dev", true, repo.Path));
        await repo.CommitFileAsync("file.txt", theirText, "Dev work");
        Ok(await repo.Git.CheckoutAsync("main", repo.Path));
        await repo.CommitFileAsync("file.txt", ourText, "Main work");
        await repo.Git.MergeBranchAsync("dev", repo.Path);

        var result = await repo.Git.GetConflictFileAsync("file.txt", ConflictKind.BothModified, repo.Path);
        var file = AssertOk(result);
        return file;
    }

    [TestMethod]
    public async Task TestReadingAConflictedFileGivesItsTwoSides()
    {
        var file = await ConflictedFileAsync("a\nb\nc\n", "a\nOURS\nc\n", "a\nTHEIRS\nc\n");

        Assert.AreEqual(1, file.Hunks.Count);
        Assert.AreEqual("OURS\n", ConflictParser.ToText(file.Hunks[0].Ours));
        Assert.AreEqual("THEIRS\n", ConflictParser.ToText(file.Hunks[0].Theirs));
        Assert.AreEqual("HEAD", file.Hunks[0].OursLabel);
        Assert.AreEqual("dev", file.Hunks[0].TheirsLabel, "Git labels the other side with the branch merged in");
    }

    // Writing back an unchanged file must produce the same bytes, or every resolution would show up
    // as a whole file rewrite in the diff
    [TestMethod]
    public async Task TestWritingBackAnUnchangedFileChangesNothing()
    {
        var file = await ConflictedFileAsync("a\nb\nc\n", "a\nOURS\nc\n", "a\nTHEIRS\nc\n");
        var before = await File.ReadAllBytesAsync(Path.Join(repo.Path, "file.txt"));

        Ok(await repo.Git.WriteConflictFileAsync(file, repo.Path));

        var after = await File.ReadAllBytesAsync(Path.Join(repo.Path, "file.txt"));
        CollectionAssert.AreEqual(before, after, "Byte for byte the same file");
    }

    [TestMethod]
    public async Task TestResolvingAndWritingStagesThePathAsResolved()
    {
        var file = await ConflictedFileAsync("a\nb\nc\n", "a\nOURS\nc\n", "a\nTHEIRS\nc\n");

        Ok(await repo.Git.WriteConflictFileAsync(ConflictParser.SetChoice(file, 0, HunkChoice.Ours), repo.Path));

        Assert.AreEqual("a\nOURS\nc\n", await File.ReadAllTextAsync(Path.Join(repo.Path, "file.txt")));
        var status = Value(await repo.Git.GetStatusAsync(repo.Path));
        Assert.AreEqual(0, status.Conflicted, "Writing also marks it resolved");
        Assert.AreEqual(0, Value(await repo.Git.GetLeftoverMarkerPathsAsync(repo.Path)).Count);
    }

    // The one that says the per line terminators are doing their job: resolving one conflict in a
    // CRLF file must not convert the rest of it
    [TestMethod]
    public async Task TestResolvingACrLfFileKeepsCrLf()
    {
        var file = await ConflictedFileAsync("a\r\nb\r\nc\r\n", "a\r\nOURS\r\nc\r\n", "a\r\nTHEIRS\r\nc\r\n");

        Ok(await repo.Git.WriteConflictFileAsync(ConflictParser.SetChoice(file, 0, HunkChoice.Theirs), repo.Path));

        var text = await File.ReadAllTextAsync(Path.Join(repo.Path, "file.txt"));
        Assert.AreEqual("a\r\nTHEIRS\r\nc\r\n", text);
    }

    // Git, not gmd, is what adds a final newline to a file that had none: the conflict it writes
    // ends '>>>>>>> dev\n' and puts a newline after 'OURS' so the '=======' can start a line, so
    // the file's missing terminator is not represented in the conflict at all and cannot be put
    // back. What gmd must not do is add one of its own — hence writing the file back unchanged is
    // asserted above, and the parser's own no-trailing-newline round trip in ConflictParserTest.
    [TestMethod]
    public async Task TestGitItselfNormalizesAMissingFinalNewline()
    {
        var file = await ConflictedFileAsync("a\nb", "a\nOURS", "a\nTHEIRS");
        var conflicted = await File.ReadAllTextAsync(Path.Join(repo.Path, "file.txt"));
        Assert.IsTrue(conflicted.EndsWith(">>>>>>> dev\n"), $"Git ended the conflict with a newline:\n{conflicted}");

        Ok(await repo.Git.WriteConflictFileAsync(ConflictParser.SetChoice(file, 0, HunkChoice.Ours), repo.Path));

        Assert.AreEqual("a\nOURS\n", await File.ReadAllTextAsync(Path.Join(repo.Path, "file.txt")));
    }

    // 'git add' would happily stage a file whose BOM gmd had dropped, so the whole file would show
    // as changed
    [TestMethod]
    public async Task TestABomIsKeptAcrossAResolve()
    {
        var bom = "﻿";
        var file = await ConflictedFileAsync($"{bom}a\nb\nc\n", $"{bom}a\nOURS\nc\n", $"{bom}a\nTHEIRS\nc\n");
        Assert.IsTrue(file.HasBom, "The file was read as having a BOM");

        Ok(await repo.Git.WriteConflictFileAsync(ConflictParser.SetChoice(file, 0, HunkChoice.Ours), repo.Path));

        var bytes = await File.ReadAllBytesAsync(Path.Join(repo.Path, "file.txt"));
        CollectionAssert.AreEqual(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3).ToArray());
    }

    // TempRepo pins 'merge.conflictStyle' to 'merge', but a user may well have set diff3 or zdiff3,
    // in which case git writes the common ancestor into the file itself and the parser has to read
    // it. Note the label is a bare sha rather than a phrase, which is why nothing keys off its text.
    [TestMethod]
    public async Task TestZdiff3ConflictStyleIsParsedWithItsBase()
    {
        await repo.GitAsync("config merge.conflictStyle zdiff3");
        var file = await ConflictedFileAsync("a\nb\nc\n", "a\nOURS\nc\n", "a\nTHEIRS\nc\n");

        var hunk = file.Hunks[0];

        Assert.IsTrue(hunk.HasBase, "zdiff3 records the common ancestor in the file");
        Assert.AreEqual("b\n", ConflictParser.ToText(hunk.Base));
        Assert.AreNotEqual("", hunk.BaseLabel, "Git labels it with the merge base sha");
    }

    // Choosing a side must drop the '|||||||' section along with the markers
    [TestMethod]
    public async Task TestResolvingAZdiff3ConflictLeavesNoBaseSection()
    {
        await repo.GitAsync("config merge.conflictStyle zdiff3");
        var file = await ConflictedFileAsync("a\nb\nc\n", "a\nOURS\nc\n", "a\nTHEIRS\nc\n");

        Ok(await repo.Git.WriteConflictFileAsync(ConflictParser.SetChoice(file, 0, HunkChoice.Ours), repo.Path));

        Assert.AreEqual("a\nOURS\nc\n", await File.ReadAllTextAsync(Path.Join(repo.Path, "file.txt")));
        Assert.AreEqual(0, Value(await repo.Git.GetLeftoverMarkerPathsAsync(repo.Path)).Count);
    }

    // ---- the common ancestor ----

    // The guard for the one thing in this feature that can be silently wrong. The base is recovered
    // by re-running the merge with '--diff3' over the index stages, and paired with the conflicts of
    // the working tree file *by position* — so if the two ever produced different regions, every
    // base would be shown against the wrong conflict and nothing would look amiss.
    [TestMethod]
    public async Task TestRecoveredBasesLineUpWithTheWorkingTreeConflicts()
    {
        var lines = Enumerable.Range(1, 30).Select(i => $"line {i}").ToList();
        await repo.CommitFileAsync("file.txt", string.Join('\n', lines) + "\n", "Initial");

        Ok(await repo.Git.CreateBranchAsync("dev", true, repo.Path));
        var theirs = lines.ToList();
        theirs[2] = "L3 THEIRS";
        theirs[11] = "L12 THEIRS";
        theirs[24] = "L25 THEIRS";
        await repo.CommitFileAsync("file.txt", string.Join('\n', theirs) + "\n", "Dev work");

        Ok(await repo.Git.CheckoutAsync("main", repo.Path));
        var ours = lines.ToList();
        ours[2] = "L3 OURS";
        ours[11] = "L12 OURS";
        ours[24] = "L25 OURS";
        await repo.CommitFileAsync("file.txt", string.Join('\n', ours) + "\n", "Main work");
        await repo.Git.MergeBranchAsync("dev", repo.Path);

        var file = Value(await repo.Git.GetConflictFileAsync("file.txt", ConflictKind.BothModified, repo.Path));
        Assert.AreEqual(3, file.Hunks.Count);
        Assert.IsFalse(file.Hunks[0].HasBase, "The default 'merge' style records no ancestor");

        var withBase = Value(await repo.Git.WithBaseAsync(file, repo.Path));

        Assert.AreEqual(3, withBase.Hunks.Count, "Recovering the base must not change the conflicts");
        Assert.AreEqual("line 3\n", ConflictParser.ToText(withBase.Hunks[0].Base));
        Assert.AreEqual("line 12\n", ConflictParser.ToText(withBase.Hunks[1].Base));
        Assert.AreEqual("line 25\n", ConflictParser.ToText(withBase.Hunks[2].Base));

        // Each side is still what it was, i.e. the bases were added and nothing else moved
        Assert.AreEqual("L3 OURS\n", ConflictParser.ToText(withBase.Hunks[0].Ours));
        Assert.AreEqual("L25 THEIRS\n", ConflictParser.ToText(withBase.Hunks[2].Theirs));
    }

    // The case that makes mapping by position wrong, against real git rather than by hand. Two
    // changes with one common line between them come back from 'git merge' as a single conflict and
    // from 'merge-file --diff3' as two — so taking its conflicts in order would leave this file's
    // one conflict holding only the first ancestor, silently missing the rest.
    [TestMethod]
    public async Task TestBaseOfAConflictThatDiff3WouldSplit()
    {
        var file = await ConflictedFileAsync(
            "head\nalpha\nmid\nbeta\ntail\n",
            "head\nOURS alpha\nmid\nOURS beta\ntail\n",
            "head\nTHEIRS alpha\nmid\nTHEIRS beta\ntail\n"
        );
        Assert.AreEqual(1, file.Hunks.Count, "Git wrote the two changes as one conflict");

        var withBase = Value(await repo.Git.WithBaseAsync(file, repo.Path));

        Assert.AreEqual(1, withBase.Hunks.Count);
        Assert.AreEqual(
            "alpha\nmid\nbeta\n",
            ConflictParser.ToText(withBase.Hunks[0].Base),
            "The whole ancestor of the joined region, including the common line between the two"
        );
    }

    // Nothing may appear in the working tree: 'git checkout-index --temp' would have been the
    // obvious way to get the stages onto disk, but it writes to the worktree root whatever its cwd,
    // and those files then show up as untracked in the very status gmd is displaying
    [TestMethod]
    public async Task TestRecoveringTheBaseLeavesNoTraceInTheWorkingTree()
    {
        var file = await ConflictedFileAsync("a\nb\nc\n", "a\nOURS\nc\n", "a\nTHEIRS\nc\n");
        var before = await repo.GitAsync("status --porcelain");

        Value(await repo.Git.WithBaseAsync(file, repo.Path));

        Assert.AreEqual(before, await repo.GitAsync("status --porcelain"), "No stray files");
        var strays = Directory.GetFiles(repo.Path, ".merge_file_*");
        Assert.AreEqual(0, strays.Length, $"Left behind: {string.Join(", ", strays)}");
        var scratch = Directory.GetDirectories(Path.Join(repo.Path, ".git"), "gmd-conflict-*");
        Assert.AreEqual(0, scratch.Length, "The scratch folder is removed");
    }

    // Already recorded in the file, so there is nothing to recover and no git command to run
    [TestMethod]
    public async Task TestZdiff3BaseIsKeptAsItIs()
    {
        await repo.GitAsync("config merge.conflictStyle zdiff3");
        var file = await ConflictedFileAsync("a\nb\nc\n", "a\nOURS\nc\n", "a\nTHEIRS\nc\n");

        var withBase = Value(await repo.Git.WithBaseAsync(file, repo.Path));

        Assert.AreEqual("b\n", ConflictParser.ToText(withBase.Hunks[0].Base));
    }

    // Both sides created the file, so there is no ancestor to show — and no error either
    [TestMethod]
    public async Task TestAddAddConflictHasNoBase()
    {
        await repo.CommitFileAsync("other.txt", "x\n", "Initial");
        Ok(await repo.Git.CreateBranchAsync("dev", true, repo.Path));
        await repo.CommitFileAsync("both.txt", "theirs\n", "Dev work");
        Ok(await repo.Git.CheckoutAsync("main", repo.Path));
        await repo.CommitFileAsync("both.txt", "ours\n", "Main work");
        await repo.Git.MergeBranchAsync("dev", repo.Path);

        var file = Value(await repo.Git.GetConflictFileAsync("both.txt", ConflictKind.BothAdded, repo.Path));
        var withBase = Value(await repo.Git.WithBaseAsync(file, repo.Path));

        Assert.AreEqual(1, withBase.Hunks.Count);
        Assert.IsFalse(withBase.Hunks[0].HasBase, "There is no common ancestor of two independent adds");
        Assert.IsFalse(withBase.HasBase, "And the file says so, which is what the resolver refuses on");
    }

    // The ancestor is recovered by re-running the merge over the index stages and matching it to the
    // file by the lines each conflict covers, so a working tree file that has been edited since git
    // wrote the conflicts into it can no longer be matched.
    //
    // That has to be an error rather than an empty ancestor. The two are indistinguishable
    // afterwards — a conflict where both sides added lines really does have an empty one — and
    // resolving to an ancestor that is empty deletes the region, so the quiet answer was to throw
    // the conflict away in the name of undoing both sides' changes to it.
    [TestMethod]
    public async Task TestAnAncestorThatCannotBeMatchedIsAnErrorRatherThanAnEmptyOne()
    {
        var file = await ConflictedFileAsync("a\nb\nc\n", "a\nOURS\nc\n", "a\nTHEIRS\nc\n");

        // A line added outside the conflict, i.e. the file no longer holds the text the ancestor
        // would be lined up against
        repo.WriteFile("file.txt", "EDITED\n" + await File.ReadAllTextAsync(Path.Join(repo.Path, "file.txt")));
        var edited = Value(await repo.Git.GetConflictFileAsync("file.txt", ConflictKind.BothModified, repo.Path));

        var result = await repo.Git.WithBaseAsync(edited, repo.Path);

        var e = AssertError(result, "An ancestor that cannot be matched is not an answer");
        StringAssert.Contains(e.Message, "could not be matched to its conflicts");
    }

    // Resolving to the ancestor is the one choice whose text is not in the working tree file, since
    // the default conflict style records no ancestor. ResolveAsync re-reads the file to line the
    // choices up against it, so it has to recover the ancestor into that same read.
    [TestMethod]
    public async Task TestResolvingToTheBaseRecoversTheAncestor()
    {
        var file = await ConflictedFileAsync("a\nb\nc\n", "a\nOURS\nc\n", "a\nTHEIRS\nc\n");
        Assert.IsFalse(file.Hunks[0].HasBase, "The default 'merge' style records no ancestor");

        Ok(
            await repo.Git.ResolveConflictFileAsync(
                "file.txt",
                ConflictKind.BothModified,
                [new HunkResolution(0, HunkChoice.Base)],
                repo.Path
            )
        );

        Assert.AreEqual("a\nb\nc\n", await File.ReadAllTextAsync(Path.Join(repo.Path, "file.txt")));
        var status = Value(await repo.Git.GetStatusAsync(repo.Path));
        Assert.AreEqual(0, status.Conflicted, "And it is marked resolved");
    }

    // A file saved with conflicts left in it is written, not staged. Staging is what 'resolved'
    // means to git: it took the file out of the conflicts git lists, so the rest could not be
    // reached from the diff, and it dropped the stages the rest is resolved from, the ancestor and
    // the two sides a whole file choice checks out.
    [TestMethod]
    public async Task TestResolvingSomeConflictsLeavesTheFileConflicted()
    {
        var lines = Enumerable.Range(1, 30).Select(i => $"line {i}").ToList();
        string Text(string at5, string at25) =>
            string.Join(
                '\n',
                lines.Select(l =>
                    l == "line 5" ? at5
                    : l == "line 25" ? at25
                    : l
                )
            ) + "\n";
        var file = await ConflictedFileAsync(
            Text("line 5", "line 25"),
            Text("OURS 5", "OURS 25"),
            Text("THEIRS 5", "THEIRS 25")
        );
        Assert.AreEqual(2, file.Hunks.Count);

        Ok(
            await repo.Git.ResolveConflictFileAsync(
                "file.txt",
                ConflictKind.BothModified,
                [new HunkResolution(0, HunkChoice.Ours), new HunkResolution(1, HunkChoice.None)],
                repo.Path
            )
        );

        var text = await File.ReadAllTextAsync(Path.Join(repo.Path, "file.txt"));
        StringAssert.Contains(text, "OURS 5\nline 6", "The first is resolved on disk");
        StringAssert.Contains(text, "<<<<<<<", "The second still has its markers");
        Assert.AreEqual(
            1,
            Value(await repo.Git.GetStatusAsync(repo.Path)).Conflicted,
            "And the file is still conflicted"
        );
        var left = Value(await repo.Git.GetConflictFileAsync("file.txt", ConflictKind.BothModified, repo.Path));
        Assert.AreEqual(
            1,
            Value(await repo.Git.WithBaseAsync(left, repo.Path)).Hunks.Count(h => h.HasBase),
            "The ancestor is still there"
        );
    }

    // The same through the file the ancestor is already in, i.e. no recovery needed
    [TestMethod]
    public async Task TestResolvingToTheBaseOfADiff3Conflict()
    {
        await repo.GitAsync("config merge.conflictStyle diff3");
        await ConflictedFileAsync("a\nb\nc\n", "a\nOURS\nc\n", "a\nTHEIRS\nc\n");

        Ok(
            await repo.Git.ResolveConflictFileAsync(
                "file.txt",
                ConflictKind.BothModified,
                [new HunkResolution(0, HunkChoice.Base)],
                repo.Path
            )
        );

        Assert.AreEqual("a\nb\nc\n", await File.ReadAllTextAsync(Path.Join(repo.Path, "file.txt")));
    }

    // A CRLF file goes through unpack-file and back as bytes, never through ICmd's stdout, which
    // strips carriage returns — so the recovered base is the real one rather than a mangled copy
    [TestMethod]
    public async Task TestBaseOfACrLfFileKeepsItsLineEndings()
    {
        var file = await ConflictedFileAsync("a\r\nb\r\nc\r\n", "a\r\nOURS\r\nc\r\n", "a\r\nTHEIRS\r\nc\r\n");

        var withBase = Value(await repo.Git.WithBaseAsync(file, repo.Path));

        Assert.AreEqual(1, withBase.Hunks.Count);
        Assert.AreEqual("b", withBase.Hunks[0].Base[0].Text, "The text is the line without its terminator");
        Assert.AreEqual("\r\n", withBase.Hunks[0].Base[0].Eol, "And the terminator survived");
    }

    // ---- the kinds with only one side, or none ----

    // Renaming the same file to two different names produces the three awkward kinds at once:
    // 'AU' for our new name, 'UA' for theirs, and 'DD' for the old one that is now on neither side.
    async Task RenameRenameAsync()
    {
        await repo.CommitFileAsync("file.txt", string.Join('\n', Enumerable.Range(1, 20)) + "\n", "Initial");
        Ok(await repo.Git.CreateBranchAsync("dev", true, repo.Path));
        await repo.GitAsync("mv file.txt theirs.txt");
        await repo.CommitAsync("Dev renames");
        Ok(await repo.Git.CheckoutAsync("main", repo.Path));
        await repo.GitAsync("mv file.txt ours.txt");
        await repo.CommitAsync("Main renames");
        await repo.GitAllowFailAsync("merge dev");
    }

    // A file only one side has must not be offered the side that does not exist: 'git checkout
    // --theirs' on it answers "does not have their version", so the resolver asks whether to keep
    // it or accept the deletion instead of offering a command git would refuse.
    [TestMethod]
    public async Task TestAFileAddedByUsHasOnlyOurSide()
    {
        await RenameRenameAsync();

        var file = Value(await repo.Git.GetConflictFileAsync("ours.txt", ConflictKind.AddedByUs, repo.Path));

        Assert.IsTrue(file.HasOurs);
        Assert.IsFalse(file.HasTheirs, "The other side renamed it to something else");
        Assert.AreEqual(0, file.Hunks.Count, "No markers, so it is a whole file question");
    }

    [TestMethod]
    public async Task TestAFileAddedByThemHasOnlyTheirSide()
    {
        await RenameRenameAsync();

        var file = Value(await repo.Git.GetConflictFileAsync("theirs.txt", ConflictKind.AddedByThem, repo.Path));

        Assert.IsFalse(file.HasOurs);
        Assert.IsTrue(file.HasTheirs);
    }

    // The old name is on neither side, so there is no version of it left to keep — the resolver
    // offers only to accept the deletion, and 'git add' there would record it rather than keep it
    [TestMethod]
    public async Task TestTheOldNameHasNeitherSide()
    {
        await RenameRenameAsync();

        var file = Value(await repo.Git.GetConflictFileAsync("file.txt", ConflictKind.BothDeleted, repo.Path));

        Assert.IsFalse(file.HasOurs);
        Assert.IsFalse(file.HasTheirs);
        Assert.IsFalse(File.Exists(Path.Join(repo.Path, "file.txt")), "And it is not in the working folder");
    }

    [TestMethod]
    public async Task TestAcceptingTheDeletionOfAPathWithNeitherSide()
    {
        await RenameRenameAsync();

        Ok(await repo.Git.DeleteConflictedAsync("file.txt", repo.Path));

        Assert.AreEqual("", await repo.GitAsync("status --porcelain -- file.txt"));
    }

    [TestMethod]
    public async Task TestKeepingAFileOnlyOneSideHas()
    {
        await RenameRenameAsync();

        Ok(await repo.Git.MarkResolvedAsync("ours.txt", repo.Path));

        // Nothing to report for it: our side already committed this name, so staging it makes the
        // index match HEAD again. What matters is that it is no longer unmerged and still there.
        Assert.AreEqual("", await repo.GitAsync("status --porcelain -- ours.txt"));
        Assert.AreEqual("", await repo.GitAsync("ls-files -u -- ours.txt"), "No longer unmerged");
        Assert.IsTrue(File.Exists(Path.Join(repo.Path, "ours.txt")), "The file is still there");
    }

    // ---- binary ----

    // A binary conflict has both sides in the index but nothing to merge as text, so it is a choice
    // of whole file. Git leaves our version in the working folder.
    [TestMethod]
    public async Task TestABinaryConflictOffersBothSidesAndNoHunks()
    {
        await repo.CommitFileAsync("seed.txt", "seed\n", "Initial");
        await WriteBinaryAndCommitAsync("bin.dat", [0x00, 0x01, 0x42, 0x00], "Add binary");
        Ok(await repo.Git.CreateBranchAsync("dev", true, repo.Path));
        await WriteBinaryAndCommitAsync("bin.dat", [0x00, 0x01, 0x54, 0x00, 0x02], "Dev binary");
        Ok(await repo.Git.CheckoutAsync("main", repo.Path));
        await WriteBinaryAndCommitAsync("bin.dat", [0x00, 0x01, 0x4F, 0x00, 0x03], "Main binary");
        await repo.Git.MergeBranchAsync("dev", repo.Path);

        var file = Value(await repo.Git.GetConflictFileAsync("bin.dat", ConflictKind.BothModified, repo.Path));

        Assert.IsTrue(file.IsBinary, "So the resolver asks rather than drawing empty columns");
        Assert.IsTrue(file.HasOurs);
        Assert.IsTrue(file.HasTheirs);
        Assert.AreEqual(0, file.Hunks.Count);
    }

    [TestMethod]
    public async Task TestUseWholeFileOnABinaryConflict()
    {
        await repo.CommitFileAsync("seed.txt", "seed\n", "Initial");
        await WriteBinaryAndCommitAsync("bin.dat", [0x00, 0x42], "Add binary");
        Ok(await repo.Git.CreateBranchAsync("dev", true, repo.Path));
        await WriteBinaryAndCommitAsync("bin.dat", [0x00, 0x54, 0x54], "Dev binary");
        Ok(await repo.Git.CheckoutAsync("main", repo.Path));
        await WriteBinaryAndCommitAsync("bin.dat", [0x00, 0x4F, 0x4F], "Main binary");
        await repo.Git.MergeBranchAsync("dev", repo.Path);

        Ok(await repo.Git.UseWholeFileAsync("bin.dat", isOurs: false, repo.Path));

        var bytes = await File.ReadAllBytesAsync(Path.Join(repo.Path, "bin.dat"));
        CollectionAssert.AreEqual(new byte[] { 0x00, 0x54, 0x54 }, bytes, "Their version, byte for byte");
        Assert.AreEqual(0, Value(await repo.Git.GetStatusAsync(repo.Path)).Conflicted);
    }

    async Task WriteBinaryAndCommitAsync(string name, byte[] bytes, string message)
    {
        await File.WriteAllBytesAsync(Path.Join(repo.Path, name), bytes);
        await repo.CommitAsync(message);
    }

    [TestMethod]
    public async Task TestUseWholeFileTakesOneSideAndResolvesIt()
    {
        await ConflictedFileAsync("a\nb\nc\n", "a\nOURS\nc\n", "a\nTHEIRS\nc\n");

        Ok(await repo.Git.UseWholeFileAsync("file.txt", isOurs: false, repo.Path));

        Assert.AreEqual("a\nTHEIRS\nc\n", await File.ReadAllTextAsync(Path.Join(repo.Path, "file.txt")));
        Assert.AreEqual(0, Value(await repo.Git.GetStatusAsync(repo.Path)).Conflicted);
    }

    // Un-resolving puts the markers back, which git can do from the resolve-undo data in the index
    // even after the path was staged
    [TestMethod]
    public async Task TestUnresolvePutsTheConflictBack()
    {
        var file = await ConflictedFileAsync("a\nb\nc\n", "a\nOURS\nc\n", "a\nTHEIRS\nc\n");
        Ok(await repo.Git.WriteConflictFileAsync(ConflictParser.SetChoice(file, 0, HunkChoice.Ours), repo.Path));

        Ok(await repo.Git.UnresolveAsync("file.txt", repo.Path));

        var status = Value(await repo.Git.GetStatusAsync(repo.Path));
        Assert.AreEqual(1, status.Conflicted, "It is an unmerged path again");
        StringAssert.Contains(await File.ReadAllTextAsync(Path.Join(repo.Path, "file.txt")), "<<<<<<<");
    }

    // A path whose name contains glob characters, which '--' alone does not protect
    [TestMethod]
    public async Task TestPathWithGlobCharactersIsMatchedLiterally()
    {
        await repo.CommitFileAsync("a1.txt", "decoy\n", "Decoy");
        await repo.CommitFileAsync("a[1].txt", "one\n", "Initial");
        Ok(await repo.Git.CreateBranchAsync("dev", true, repo.Path));
        await repo.CommitFileAsync("a[1].txt", "dev\n", "Dev work");
        Ok(await repo.Git.CheckoutAsync("main", repo.Path));
        await repo.CommitFileAsync("a[1].txt", "main\n", "Main work");
        await repo.Git.MergeBranchAsync("dev", repo.Path);

        Ok(await repo.Git.UseWholeFileAsync("a[1].txt", isOurs: true, repo.Path));

        Assert.AreEqual(0, Value(await repo.Git.GetStatusAsync(repo.Path)).Conflicted);
        Assert.AreEqual(
            "decoy\n",
            await File.ReadAllTextAsync(Path.Join(repo.Path, "a1.txt")),
            "The decoy is untouched"
        );
    }

    [TestMethod]
    public async Task TestCommitDiffRoundTrip()
    {
        await repo.CommitFileAsync("file.txt", "one\ntwo\nthree\n", "First");
        var c2 = await repo.CommitFileAsync("file.txt", "one\nchanged\nthree\n", "Second");

        var diff = Value(await repo.Git.GetCommitDiffAsync(c2, 6, repo.Path));

        Assert.AreEqual(c2, diff.Id);
        Assert.AreEqual("Test User <test@example.com>", diff.Author);
        Assert.AreEqual("Second", diff.Message);

        var fileDiff = diff.FileDiffs.Single();
        Assert.AreEqual("file.txt", fileDiff.PathBefore);
        Assert.AreEqual("file.txt", fileDiff.PathAfter);
        Assert.AreEqual(DiffMode.DiffModified, fileDiff.DiffMode);
        Assert.IsFalse(fileDiff.IsRenamed);
        Assert.IsFalse(fileDiff.IsBinary);

        var section = fileDiff.SectionDiffs.Single();
        Assert.AreEqual(1, section.LeftLine);
        Assert.AreEqual(3, section.LeftCount);
        Assert.AreEqual(1, section.RightLine);
        Assert.AreEqual(3, section.RightCount);
        Assert.AreEqual(
            "DiffSame 'one', DiffRemoved 'two', DiffAdded 'changed', DiffSame 'three'",
            string.Join(", ", section.LineDiffs.Select(l => $"{l.DiffMode} '{l.Line}'"))
        );
    }

    // Git's output is read as the parsers expect it whatever the user's config says, since a setting
    // changes the output of every command, a pipe's included: color, a diff program of its own, other
    // or no 'a/' and 'b/' before the paths, the refs after a commit id, a shortened id. Each of them
    // broke every diff gmd showed, or the commit ids in it.
    [TestMethod]
    [DataRow("diff.noprefix true")]
    [DataRow("diff.mnemonicPrefix true")]
    [DataRow("diff.external false")]
    [DataRow("color.ui always")]
    [DataRow("log.decorate short")]
    [DataRow("log.abbrevCommit true")]
    public async Task TestDiffsAreReadWhateverTheConfigSays(string setting)
    {
        var c1 = await repo.CommitFileAsync("file.txt", "one\n", "First");
        var c2 = await repo.CommitFileAsync("file.txt", "one\ntwo\n", "Second");
        repo.WriteFile("file.txt", "one\ntwo\nthree\n");
        await repo.GitAsync($"config {setting}");

        var commit = Value(await repo.Git.GetCommitDiffAsync(c2, 6, repo.Path));
        var uncommitted = Value(await repo.Git.GetUncommittedDiffAsync(6, repo.Path));
        var range = Value(await repo.Git.GetDiffRangeAsync(c2, c2, "Range", 6, repo.Path));
        var refs = Value(await repo.Git.GetPreviewMergeDiffAsync(c1, c2, "Refs", 6, repo.Path));
        var history = Value(await repo.Git.GetFileDiffAsync("file.txt", 6, repo.Path));
        var lines = Value(await repo.Git.GetLineHistoryAsync("file.txt", 2, 2, "", 0, repo.Path));

        Assert.AreEqual($"{c2} file.txt +two", Summary(commit));
        Assert.AreEqual(" file.txt +three", Summary(uncommitted));
        Assert.AreEqual(" file.txt +two", Summary(range));
        Assert.AreEqual(" file.txt +two", Summary(refs));
        Assert.AreEqual($"{c2} file.txt +two", Summary(history[0]));
        Assert.AreEqual($"{c2} file.txt +two", Summary(lines[0]));

        static string Summary(CommitDiff diff) =>
            $"{diff.Id} "
            + string.Join(
                ", ",
                diff.FileDiffs.Select(f =>
                    f.PathAfter
                    + string.Concat(
                        f.SectionDiffs.SelectMany(s => s.LineDiffs)
                            .Where(l => l.DiffMode == DiffMode.DiffAdded)
                            .Select(l => $" +{l.Line}")
                    )
                )
            );
    }

    // The paths of a diff as git writes them: quoted when they have a character that is not ASCII,
    // which made the diff throw, and not when they have a space, which split a path with ' b/' in it
    // in the wrong place. And the hunks of a file whose mode changed too, which were lost.
    [TestMethod]
    public async Task TestDiffOfFilesWithAnyName()
    {
        await repo.CommitFileAsync("base.txt", "one\n", "First");
        Directory.CreateDirectory(Path.Join(repo.Path, "x b"));
        repo.WriteFile("x b/y.txt", "y\n");
        repo.WriteFile("Ärende.md", "x\n");
        await repo.GitAsync("mv base.txt bäse.txt");
        var c2 = await repo.CommitAsync("Second");
        repo.WriteFile("x b/y.txt", "y\nz\n");
        await repo.GitAsync("add .");
        await repo.GitAsync("update-index --chmod=+x \"x b/y.txt\"");
        await repo.GitAsync("commit -m Third");
        var c3 = await repo.HeadIdAsync();

        var second = Value(await repo.Git.GetCommitDiffAsync(c2, 6, repo.Path));
        var third = Value(await repo.Git.GetCommitDiffAsync(c3, 6, repo.Path));

        Assert.AreEqual(
            "base.txt bäse.txt DiffModified, x b/y.txt x b/y.txt DiffAdded, Ärende.md Ärende.md DiffAdded",
            string.Join(", ", second.FileDiffs.Select(f => $"{f.PathBefore} {f.PathAfter} {f.DiffMode}"))
        );
        var file = third.FileDiffs.Single();
        Assert.AreEqual("x b/y.txt", file.PathAfter);
        Assert.AreEqual("z", file.SectionDiffs.Single().LineDiffs.Single(l => l.DiffMode == DiffMode.DiffAdded).Line);
    }

    // A file with a name git quotes, here for the 'Ä', through what is done to a file by its name.
    // The status gave the name with git's octal escapes, so it could not be committed by name,
    // discarded or blamed, and the list of a commit's files to pick one from had it the same way.
    [TestMethod]
    public async Task TestAFileWithANameGitQuotes()
    {
        await repo.CommitFileAsync("Ärende.md", "one\n", "First");
        repo.WriteFile("Ärende.md", "one\ntwo\n");
        repo.WriteFile("nöw.txt", "new\n");

        var status = Value(await repo.Git.GetStatusAsync(repo.Path));
        CollectionAssert.AreEqual(new[] { "Ärende.md" }, status.ModifiedFiles);
        CollectionAssert.AreEqual(new[] { "nöw.txt" }, status.AddedFiles);
        Directory.CreateDirectory(Path.Join(repo.Path, ".git", "info"));
        File.AppendAllText(Path.Join(repo.Path, ".git", "info", "exclude"), "*.log\n");
        repo.WriteFile("lög.log", "ignored\n");
        CollectionAssert.AreEqual(new[] { "lög.log" }, Value(await repo.Git.GetIgnoredFilesAsync(repo.Path)).ToArray());

        Ok(await repo.Git.CommitFilesAsync("Second", false, status.ModifiedFiles, repo.Path));
        Ok(await repo.Git.UndoUncommittedFileAsync(status.AddedFiles[0], repo.Path));

        Assert.AreEqual("", await repo.GitAsync("status --porcelain"), "Committed, and the new file discarded");
        var files = Value(await repo.Git.GetFilePathsAsync("HEAD", repo.Path));
        CollectionAssert.AreEqual(new[] { "Ärende.md" }, files.ToArray());
        var blame = Value(await repo.Git.GetBlameAsync(files[0], "HEAD", repo.Path));
        Assert.AreEqual("Ärende.md", blame.CommitById[blame.Lines[1].CommitId].Path);
    }

    // A message is one argument to git whatever it holds. In quotes with only its '"' escaped, a
    // message with '\"' in it, or that ended with a '\', was split into more arguments: cut short,
    // and the rest taken as paths to commit.
    [TestMethod]
    public async Task TestMessagesWithQuotesAndBackslashes()
    {
        const string message = """Escape \"quotes\" in C:\temp\""";
        await repo.CommitFileAsync("file.txt", "one\n", message);
        repo.WriteFile("file.txt", "two\n");
        Ok(await repo.Git.CommitFilesAsync($"{message} again", false, ["file.txt"], repo.Path));
        Ok(await repo.Git.AddAnnotatedTagAsync("v1", message, await repo.HeadIdAsync(), repo.Path));
        repo.WriteFile("file.txt", "three\n");
        Ok(await repo.Git.StashAsync(message, repo.Path));

        Assert.AreEqual($"{message} again\n{message}", await repo.GitAsync("log --format=%s"));
        Assert.AreEqual(message, await repo.GitAsync("tag -l --format=%(contents:subject) v1"));
        Assert.AreEqual($"On main: {message}", await repo.GitAsync("stash list --format=%s"));
    }

    // A repository of SHA-256 ids, 64 hex characters where SHA-1's are 40. The log, branches, tags
    // and diffs read, but blame took an id to be 40 characters and failed on every file, and the
    // record of origin's tags was read as empty, so no tag was on origin.
    [TestMethod]
    public async Task TestARepositoryOfSha256Ids()
    {
        using var sha256 = await TempRepo.CreateSha256Async();
        var c1 = await sha256.CommitFileAsync("file.txt", "one\n", "First");
        Assert.AreEqual(64, c1.Length, "A SHA-256 id");
        await sha256.AddOriginAsync();
        Ok(await sha256.Git.PushBranchAsync("main", sha256.Path));
        Ok(await sha256.Git.AddTagAsync("v1", c1, sha256.Path));
        Ok(await sha256.Git.PushTagAsync("v1", sha256.Path));
        sha256.WriteFile("file.txt", "one\ntwo\n");

        var blame = Value(await sha256.Git.GetBlameAsync("file.txt", "", sha256.Path));
        var log = Value(await sha256.Git.GetLogAsync(10, sha256.Path));
        var diff = Value(await sha256.Git.GetCommitDiffAsync(c1, 6, sha256.Path));
        Ok(await sha256.Git.FetchAsync(sha256.Path));
        var onOrigin = Value(await sha256.Git.GetTrackedRemoteTagsAsync(sha256.Path));

        var uncommittedId = new string('0', 64);
        Assert.AreEqual($"{c1} {uncommittedId}", string.Join(" ", blame.Lines.Select(l => l.CommitId)));
        Assert.IsTrue(blame.CommitById[uncommittedId].IsUncommitted);
        Assert.AreEqual(c1, log.Single().Id);
        Assert.AreEqual("file.txt", diff.FileDiffs.Single().PathAfter);
        Assert.AreEqual(c1, onOrigin["v1"], "Kept through the fetch, which prunes the record");
        Assert.AreEqual("v1", await TagNamesOf(sha256), "The fetch deleted no tag");
    }

    static async Task<string> TagNamesOf(TempRepo repo) =>
        string.Join(", ", AssertOk(await repo.Git.GetTagsAsync(repo.Path)).Select(t => t.Name).Order());

    // With log.showSignature git checks the signature of each signed commit and writes what it
    // found before the commit, on stdout, in the log's own output, so a signed commit's id was the
    // text of that check
    [TestMethod]
    public async Task TestASignedCommitIsReadWhenTheConfigShowsSignatures()
    {
        await repo.UseSshSigningKeyAsync();
        await repo.CommitFileAsync("file.txt", "one\n", "First");
        repo.WriteFile("file.txt", "two\n");
        await repo.GitAsync("commit -S -am Signed");
        var signed = await repo.HeadIdAsync();
        await repo.GitAsync("config log.showSignature true");

        var log = Value(await repo.Git.GetLogAsync(10, repo.Path));
        var diff = Value(await repo.Git.GetCommitDiffAsync(signed, 6, repo.Path));
        var reflog = Value(await repo.Git.GetReflogAsync(repo.Path));

        Assert.AreEqual($"{signed} Signed", $"{log[0].Id} {log[0].Subject}");
        Assert.AreEqual($"{signed} Signed", $"{diff.Id} {diff.Message}");
        Assert.AreEqual($"{signed} commit: Signed", $"{reflog[0].Id} {reflog[0].Message}");
    }

    // What hiding whitespace counts on of git: with it left out a file whose changes are all whitespace
    // has no diff at all, which is why the view finds such files in the diff with it (DiffWhitespace),
    // and a line whose spaces alone changed is unchanged, while one that changed more is still a change
    [TestMethod]
    public async Task TestADiffCanLeaveOutWhitespace()
    {
        await repo.CommitFileAsync("a.txt", "one\ntwo\n", "First");
        await repo.CommitFileAsync("b.txt", "same\n", "Second");
        repo.WriteFile("a.txt", "  one\nTWO\n");
        repo.WriteFile("b.txt", "same  \n");
        var id = await repo.CommitAsync("Spaces and a change");

        var all = Value(await repo.Git.GetCommitDiffAsync(id, 6, repo.Path));
        var hidden = Value(
            await repo.Git.GetCommitDiffAsync(id, new DiffOptions(6, IsIgnoreWhitespace: true), repo.Path)
        );

        Assert.AreEqual("a.txt, b.txt", string.Join(", ", all.FileDiffs.Select(f => f.PathAfter)));
        Assert.AreEqual("a.txt", string.Join(", ", hidden.FileDiffs.Select(f => f.PathAfter)));
        var lines = hidden.FileDiffs[0].SectionDiffs.SelectMany(s => s.LineDiffs).Select(l => $"{l.DiffMode} {l.Line}");
        Assert.AreEqual("DiffSame   one\nDiffRemoved two\nDiffAdded TWO", string.Join("\n", lines));
    }

    // What the diff view's '+' and '-' keys actually buy: git shows more unchanged lines around
    // the change, and a context larger than the file stops at its ends rather than failing, which
    // is how 'whole file' is asked for. Canned output cannot catch this one — it is git's own
    // behavior, and the value used for the whole file is well outside what any test fixture has.
    [TestMethod]
    public async Task TestMoreContextShowsMoreOfTheFile()
    {
        var lines = Enumerable.Range(1, 60).Select(i => $"line {i}").ToList();
        await repo.CommitFileAsync("file.txt", string.Join("\n", lines) + "\n", "First");

        lines[29] = "line 30 changed";
        var c2 = await repo.CommitFileAsync("file.txt", string.Join("\n", lines) + "\n", "Second");

        // 6 and 15 lines either side of the one changed line, then all 59 lines that did not change
        Assert.AreEqual(12, await SameLineCountAsync(6));
        Assert.AreEqual(30, await SameLineCountAsync(15));
        Assert.AreEqual(
            59,
            await SameLineCountAsync(gmd.Cui.Diff.DiffContext.WholeFile),
            "The rest of the 60 line file"
        );

        async Task<int> SameLineCountAsync(int contextLines)
        {
            var diff = Value(await repo.Git.GetCommitDiffAsync(c2, contextLines, repo.Path));

            return diff
                .FileDiffs.Single()
                .SectionDiffs.Sum(s => s.LineDiffs.Count(l => l.DiffMode == DiffMode.DiffSame));
        }
    }

    // GetUncommittedDiffAsync stages the changes into a copy of the index and diffs that, since a diff
    // of untracked files is not otherwise possible. This pins that the working folder is left as
    // it was, which the FakeCmd tests can only assert the git commands for.
    [TestMethod]
    public async Task TestUncommittedDiffLeavesTheStatusUnchanged()
    {
        await repo.CommitFileAsync("mod.txt", "one\n", "First");
        await repo.CommitFileAsync("del.txt", "two\n", "Second");

        repo.WriteFile("mod.txt", "one\nchanged\n");
        repo.DeleteFile("del.txt");
        repo.WriteFile("new.txt", "new\n");

        var diff = Value(await repo.Git.GetUncommittedDiffAsync(6, repo.Path));

        Assert.AreEqual("Uncommitted changes", diff.Message);
        Assert.AreEqual(
            "del.txt DiffRemoved, mod.txt DiffModified, new.txt DiffAdded",
            string.Join(", ", diff.FileDiffs.Select(f => $"{f.PathAfter} {f.DiffMode}"))
        );

        var status = Value(await repo.Git.GetStatusAsync(repo.Path));
        Assert.AreEqual("M:1,A:1,D:1,C:0,R:0", status.ToString(), "The staged changes were reset again");
    }

    // What the user staged is left staged, however they did it; the diff used to stage everything
    // and then 'git reset', which wiped it. It still shows what staging is needed for: a new file,
    // and a file moved without 'git mv' as a rename rather than as one deleted and one added.
    [TestMethod]
    public async Task TestUncommittedDiffKeepsWhatIsStaged()
    {
        await repo.CommitFileAsync("staged.txt", "one\n", "First");
        await repo.CommitFileAsync("moved.txt", "one\ntwo\nthree\nfour\nfive\n", "Second");
        repo.WriteFile("staged.txt", "one\nstaged\n");
        await repo.GitAsync("add staged.txt");
        File.Move(Path.Join(repo.Path, "moved.txt"), Path.Join(repo.Path, "renamed.txt"));
        repo.WriteFile("new.txt", "new\n");
        var staged = await repo.GitAsync("diff --cached --name-status");

        var diff = Value(await repo.Git.GetUncommittedDiffAsync(6, repo.Path));

        Assert.AreEqual(
            "new.txt DiffAdded, moved.txt -> renamed.txt, staged.txt DiffModified",
            string.Join(
                ", ",
                diff.FileDiffs.Select(f =>
                    f.IsRenamed ? $"{f.PathBefore} -> {f.PathAfter}" : $"{f.PathAfter} {f.DiffMode}"
                )
            )
        );
        Assert.AreEqual("M\tstaged.txt", staged.Trim());
        Assert.AreEqual(staged, await repo.GitAsync("diff --cached --name-status"), "Staged as it was");
    }

    // Discarding a file puts it back as it was in the last commit, as the question before it says,
    // in the index as well: staged with another tool, which the diff no longer undoes, a change used
    // to stay and a new file to be left in the index when discarding restored from the index alone
    [TestMethod]
    public async Task TestDiscardingAFileTakesItBackToTheLastCommit()
    {
        await repo.CommitFileAsync("staged.txt", "one\n", "First");
        await repo.CommitFileAsync("deleted.txt", "kept\n", "Second");
        repo.WriteFile("staged.txt", "one\nstaged\n");
        await repo.GitAsync("add staged.txt");
        repo.WriteFile("staged.txt", "one\nstaged\nand more\n");
        repo.WriteFile("new.txt", "new\n");
        await repo.GitAsync("add new.txt");
        await repo.GitAsync("rm -q deleted.txt");
        repo.WriteFile("untracked.txt", "untracked\n");

        foreach (var path in new[] { "staged.txt", "new.txt", "deleted.txt", "untracked.txt" })
            AssertOk(await repo.Git.UndoUncommittedFileAsync(path, repo.Path));

        Assert.AreEqual("", await repo.GitAsync("status --porcelain"), "Nothing left, staged or not");
        Assert.AreEqual("one\n", File.ReadAllText(Path.Join(repo.Path, "staged.txt")));
        Assert.AreEqual("kept\n", File.ReadAllText(Path.Join(repo.Path, "deleted.txt")));
        Assert.IsFalse(File.Exists(Path.Join(repo.Path, "new.txt")));
    }

    // With no commit yet, every file is new, staged or not, and is deleted
    [TestMethod]
    public async Task TestDiscardingAFileBeforeTheFirstCommitDeletesIt()
    {
        repo.WriteFile("staged.txt", "staged\n");
        await repo.GitAsync("add staged.txt");
        repo.WriteFile("untracked.txt", "untracked\n");

        AssertOk(await repo.Git.UndoUncommittedFileAsync("staged.txt", repo.Path));
        AssertOk(await repo.Git.UndoUncommittedFileAsync("untracked.txt", repo.Path));

        Assert.AreEqual("", await repo.GitAsync("status --porcelain"));
        Assert.IsFalse(File.Exists(Path.Join(repo.Path, "staged.txt")));
    }

    // The search's 'file:' term: the commits that changed a file whose path contains the text, in
    // any case and at any depth, newest first. Pins the pathspec, whose '*' crossing '/' is a git
    // default rather than anything gmd does.
    [TestMethod]
    public async Task TestTheCommitsChangingAFile()
    {
        Directory.CreateDirectory(Path.Join(repo.Path, "src"));
        var c1 = await repo.CommitFileAsync("src/Program.cs", "one\n", "Add program");
        await repo.CommitFileAsync("README.md", "readme\n", "Add readme");
        var c3 = await repo.CommitFileAsync("src/Program.cs", "two\n", "Change program");

        var ids = Value(await repo.Git.GetIdsChangingFilesAsync("program", 100, repo.Path));

        CollectionAssert.AreEqual(new[] { c3, c1 }, ids.ToArray());
        Assert.AreEqual(0, Value(await repo.Git.GetIdsChangingFilesAsync("nothing", 100, repo.Path)).Count);
    }

    // The search's 'change:' term: the commits that added or removed the text, in any case, and not
    // one that only touched the line it is on, which the pickaxe counts rather than greps
    [TestMethod]
    public async Task TestTheCommitsChangingAText()
    {
        var added = await repo.CommitFileAsync("a.cs", "var retryCount = 3;\n", "Add retries");
        await repo.CommitFileAsync("a.cs", "var retryCount = 5;\n", "More retries");
        var removed = await repo.CommitFileAsync("a.cs", "var tries = 5;\n", "Rename");

        var ids = Value(await repo.Git.GetIdsChangingTextAsync("RETRYCOUNT", 100, repo.Path));

        CollectionAssert.AreEqual(new[] { removed, added }, ids.ToArray());
    }

    // The history of lines: the commits that changed them, followed past a change above them that
    // moved them, and not the ones that changed only other lines
    [TestMethod]
    public async Task TestTheHistoryOfLines()
    {
        await repo.CommitFileAsync("a.txt", "one\ntwo\n", "Add lines");
        await repo.CommitFileAsync("a.txt", "one\nTWO\n", "Change two");
        await repo.CommitFileAsync("a.txt", "zero\none\nTWO\n", "Add a line above");
        await repo.CommitFileAsync("a.txt", "zero\nONE\nTWO\n", "Change one");

        var history = Value(await repo.Git.GetLineHistoryAsync("a.txt", 3, 3, "", 0, repo.Path));

        CollectionAssert.AreEqual(new[] { "Change two", "Add lines" }, history.Select(d => d.Message).ToArray());
    }

    // A diverged branch is refused by 'git pull' until git is told how to join the two sides, which
    // is why gmd asks. Once the answer is saved where git reads it, the pull merges, or rebases the
    // local commit on top of the remote one.
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task TestPullingADivergedBranch(bool isRebase)
    {
        await repo.CommitFileAsync("a.txt", "a\n", "Initial");
        await repo.AddOriginAsync();
        await repo.GitAsync("push -q --set-upstream origin main");
        var remote = await repo.CommitFileAsync("b.txt", "b\n", "Remote");
        await repo.GitAsync("push -q origin main");
        await repo.GitAsync("reset -q --hard HEAD~1");
        await repo.CommitFileAsync("c.txt", "c\n", "Local");
        if (Value(await repo.Git.IsPullWayConfiguredAsync("main", repo.Path)))
            Assert.Inconclusive("The system git config says how to pull, which this test needs unset");

        var refused = AssertError(await repo.Git.PullCurrentBranchAsync(repo.Path), "Git will not guess");
        StringAssert.Contains(refused.AllMessages(), "divergent branches");

        Ok(await repo.Git.SetPullRebaseAsync(isRebase, repo.Path));
        Assert.IsTrue(Value(await repo.Git.IsPullWayConfiguredAsync("main", repo.Path)));
        Ok(await repo.Git.PullCurrentBranchAsync(repo.Path));

        var parents = (await repo.GitAsync("log -1 --format=%P")).Trim().Split(' ');
        Assert.AreEqual(isRebase ? 1 : 2, parents.Length, isRebase ? "One line" : "A merge");
        if (isRebase)
            Assert.AreEqual(remote, parents[0], "The local commit is on top of the remote one");
    }

    // The race a force push used to lose: someone else pushes to origin, the background fetch brings
    // it in, and only then the user, who saw origin as it was before, force pushes. A bare
    // --force-with-lease leases on the remote-tracking branch, which the fetch moved, so it passes and
    // the commit no one here saw is gone; a lease on the commit seen refuses.
    [TestMethod]
    public async Task TestAForcePushLeasesOnTheCommitSeenRatherThanTheOneFetched()
    {
        await repo.CommitFileAsync("a.txt", "a\n", "Initial");
        await repo.AddOriginAsync();
        await repo.GitAsync("push -q --set-upstream origin main");
        var seen = await repo.HeadIdAsync();
        var others = await repo.CommitFileAsync("b.txt", "b\n", "Someone else's");
        await repo.GitAsync("push -q origin main"); // As pushed elsewhere and fetched here
        await repo.GitAsync("reset -q --hard HEAD~1");
        var local = await repo.CommitFileAsync("c.txt", "c\n", "Local");
        await repo.GitAsync("push --dry-run --force-with-lease"); // What the bare lease would have let through

        var refused = AssertError(await repo.Git.PushForceAsync("main", "origin/main", seen, repo.Path));

        StringAssert.Contains(refused.Message, "origin/main has changed since gmd showed it");
        Assert.AreEqual(others, await OriginMainAsync());

        Ok(await repo.Git.PushForceAsync("main", "origin/main", others, repo.Path));
        Assert.AreEqual(local, await OriginMainAsync(), "Leased on what origin has, it goes through");

        async Task<string> OriginMainAsync() =>
            (await repo.GitAsync("ls-remote origin refs/heads/main")).Split('\t')[0];
    }

    // Unwraps a result, failing the test with the git error if the command failed
    // The dry run is read by git's own words ("Would remove ..."), so this is the canary for them: an
    // ignored file and an ignored folder named once, and the untracked and tracked ones left out
    [TestMethod]
    public async Task TestTheIgnoredFilesAreTheIgnoredFileAndFolder()
    {
        using var repo = await TempRepo.CreateAsync();
        await repo.CommitFileAsync(".gitignore", ".env\nbin/\n", "Ignore");
        File.WriteAllText(Path.Join(repo.Path, ".env"), "TOKEN=secret\n");
        Directory.CreateDirectory(Path.Join(repo.Path, "bin"));
        File.WriteAllText(Path.Join(repo.Path, "bin", "out.dll"), "x");
        File.WriteAllText(Path.Join(repo.Path, "notes.txt"), "untracked\n");

        var files = Value(await repo.Git.GetIgnoredFilesAsync(repo.Path));

        CollectionAssert.AreEquivalent(new[] { ".env", "bin/" }, files.ToArray());
    }

    // Deleting the ignored files deletes those alone: a change, a new file and the tracked files stay
    [TestMethod]
    public async Task TestDeleteIgnoredFilesLeavesTheUncommittedChanges()
    {
        using var repo = await TempRepo.CreateAsync();
        await repo.CommitFileAsync(".gitignore", ".env\nbin/\n", "Ignore");
        await repo.CommitFileAsync("file.txt", "one\n", "Add file");
        File.WriteAllText(Path.Join(repo.Path, ".env"), "TOKEN=secret\n");
        Directory.CreateDirectory(Path.Join(repo.Path, "bin"));
        File.WriteAllText(Path.Join(repo.Path, "bin", "out.dll"), "x");
        File.WriteAllText(Path.Join(repo.Path, "file.txt"), "two\n");
        File.WriteAllText(Path.Join(repo.Path, "notes.txt"), "untracked\n");

        Ok(await repo.Git.DeleteIgnoredFilesAsync(repo.Path));

        Assert.IsFalse(File.Exists(Path.Join(repo.Path, ".env")));
        Assert.IsFalse(Directory.Exists(Path.Join(repo.Path, "bin")));
        Assert.AreEqual("two\n", File.ReadAllText(Path.Join(repo.Path, "file.txt")));
        Assert.IsTrue(File.Exists(Path.Join(repo.Path, "notes.txt")));
    }

    // A commit of some files only, as the commit dialog's checklist makes it: the ticked files are
    // committed, a new one and a deleted one as well, and every other change is left uncommitted.
    // A path is literal: 'file*.txt' would match 'file1.txt' too as a pattern.
    [TestMethod]
    public async Task TestCommitFilesCommitsThoseFilesOnly()
    {
        if (OperatingSystem.IsWindows())
            Assert.Inconclusive("A file name with '*' in it");

        using var repo = await TempRepo.CreateAsync();
        await repo.CommitFileAsync("file1.txt", "one\n", "Add file1");
        await repo.CommitFileAsync("file*.txt", "star\n", "Add file*");
        await repo.CommitFileAsync("gone.txt", "gone\n", "Add gone");
        File.WriteAllText(Path.Join(repo.Path, "file1.txt"), "one changed\n");
        File.WriteAllText(Path.Join(repo.Path, "file*.txt"), "star changed\n");
        File.WriteAllText(Path.Join(repo.Path, "new.txt"), "new\n");
        File.Delete(Path.Join(repo.Path, "gone.txt"));

        Ok(await repo.Git.CommitFilesAsync("Some of it", false, ["file*.txt", "new.txt", "gone.txt"], repo.Path));

        Assert.AreEqual("Some of it", await repo.GitAsync("log -1 --format=%s"));
        Assert.AreEqual(
            "M\tfile*.txt\nD\tgone.txt\nA\tnew.txt",
            (await repo.GitAsync("show --name-status --format= HEAD")).Trim()
        );
        Assert.AreEqual(" M file1.txt", (await repo.GitAsync("status --porcelain")).TrimEnd(), "Left as it was");
    }

    static T Value<T>(Result<T> result)
        where T : notnull => AssertOk(result, "Git failed");

    static void Ok(Result result) => AssertOk(result, "Git failed");
}
