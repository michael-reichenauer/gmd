namespace gmd.Git.Private;

interface IReflogService
{
    Task<Result<IReadOnlyList<ReflogEntry>>> GetReflogAsync(string wd);
    Task<Result<IReadOnlyList<ReflogEntry>>> GetRefReflogsAsync(IReadOnlyList<string> refs, string wd);
}

// The reflogs of the repository: every local branch's, HEAD's and every other worktree's HEAD's.
// They are local, and expire (by default after 90 days, 30 for commits no longer reachable), but
// while they last they are the one record of which branch a commit was made on and which branch a
// branch was started from, which is what the branch inference is otherwise left to guess.
class ReflogService : IReflogService
{
    readonly ICmd cmd;

    internal ReflogService(ICmd cmd)
    {
        this.cmd = cmd;
    }

    // One line per entry: the commit, the entry's selector ('refs/heads/dev@{2}') and the message,
    // separated by NUL, since a message is a commit subject and can hold anything but a newline.
    // Each ref's entries are listed latest first, but the refs are interleaved, by time. A reflog is
    // read as a log, so without the signature check config can ask for (log.showSignature), which
    // git writes in front of the entry of a signed commit.
    const string EntryFormat = "--no-show-signature --format=%H%x00%gD%x00%gs";

    // Only the reflogs used: '--all' for the HEAD of every worktree, less every ref under 'refs/',
    // and the local branches back. The remote branches' would be most of it, every fetch adds to
    // them, and each entry is a commit git reads, on every read of the repo. Less this worktree's
    // HEAD under its other name as well: an older git, 2.43 for one, lists it twice, as 'HEAD' and
    // as it is named from the other worktrees, and each entry would be read as two.
    public async Task<Result<IReadOnlyList<ReflogEntry>>> GetReflogAsync(string wd)
    {
        var result = await cmd.RunAsync(
            "git",
            $"reflog show --exclude=refs/* --all --glob=refs/heads/* {EntryFormat}",
            wd,
            true
        );
        if (result is not string output)
            return result.Error;

        var ownHead = OwnHeadName(wd);
        return Parse(output).Where(e => e.Ref != ownHead).ToList();
    }

    // What the other worktrees call the HEAD of the worktree in the folder: 'main-worktree/HEAD' for
    // the main one and 'worktrees/<name>/HEAD' for a linked one, named as its git dir is. The folder
    // is the root of the worktree, as every wd is.
    internal static string OwnHeadName(string wd) =>
        GitDir.Resolve(wd) is GitDirInfo { IsLinkedWorktree: true } info
            ? $"worktrees/{Path.GetFileName(info.GitDirPath)}/HEAD"
            : "main-worktree/HEAD";

    // The reflogs of the given refs only, e.g. 'refs/remotes/origin/dev', for the few remote branches
    // whose reflog is asked about. A ref with no reflog is left out rather than failing the rest.
    public async Task<Result<IReadOnlyList<ReflogEntry>>> GetRefReflogsAsync(IReadOnlyList<string> refs, string wd)
    {
        if (refs.Count == 0)
            return new List<ReflogEntry>();

        var result = await cmd.RunAsync("git", $"reflog show {EntryFormat} {string.Join(' ', refs)}", wd, true);
        if (result is not string output)
            return result.Error;

        return Parse(output).ToList();
    }

    internal static IEnumerable<ReflogEntry> Parse(string output)
    {
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split('\0');
            if (parts.Length != 3)
                continue;

            var selector = parts[1];
            var at = selector.LastIndexOf("@{");
            if (at < 1 || !selector.EndsWith('}') || !int.TryParse(selector[(at + 2)..^1], out var index))
                continue;

            yield return new ReflogEntry(parts[0], selector[..at], index, parts[2]);
        }
    }
}
