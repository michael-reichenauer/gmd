using gmd.Common;
using gmd.Cui.Common.Content;
using gmd.Cui.Common.Domain;
using gmd.Cui.Common.Drawing;
using gmd.Cui.Graphs;
using gmd.Cui.RepoView.Model;
using gmd.Cui.Worktrees;
using gmd.Server;

namespace gmd.Cui.RepoView;

interface IRepoWriter
{
    IEnumerable<Text> ToPage(
        IRepoSnapshot repo,
        int firstRow,
        int rowCount,
        int currentIndex,
        string hooverBranchName,
        int hooverIndex,
        int width,
        Selection selection
    );
}

// Writes the rows of the log that the view shows now: for each commit the graph (GraphWriter), the
// margin markers (diff mark or stash, checked out, ahead or behind), the subject with the branch
// tips and tags, the short id, the author and the time. A merge says what it is of rather than its
// subject, see SubjectOf. The log view asks it for a page of rows as
// it draws, so only the rows on screen are ever made as text. The cursor's and a selection's
// highlights are put on here as well, and the hoovered branch is passed on to the graph to show.
class RepoWriter : IRepoWriter
{
    const int markersWidth = 3; //  1 current marker and 1 ahead/behind and one space

    readonly IBranchColorService branchColorService;
    readonly IGraphWriter graphWriter;
    readonly DiffMark diffMark;
    readonly Config config;

    // Before a merge's description, shown in place of its subject, so that it is not taken for one:
    // the graph's own sign of a branch merged in
    internal const string MergeMarker = "╮ ";

    // The widths of a row's columns for one view width, worked out once per page: the graph is cut
    // to leave room for the text, and as the view gets narrower the author and time are narrowed,
    // the id is dropped, and then the author and time too, the subject taking what is left.
    record Columns(int Subject, int Sid, int Author, int Time, int GraphWidth);

    public RepoWriter(
        IBranchColorService branchColorService,
        IGraphWriter graphWriter,
        DiffMark diffMark,
        Config config
    )
    {
        this.config = config;
        this.branchColorService = branchColorService;
        this.graphWriter = graphWriter;
        this.diffMark = diffMark;
    }

    public IEnumerable<Text> ToPage(
        IRepoSnapshot repo,
        int firstRow,
        int count,
        int currentIndex,
        string hooverBranchName,
        int hooverIndex,
        int width,
        Selection selection
    )
    {
        if (!repo.Repo.ViewCommits.Any() || count == 0)
            return new List<Text>();
        if (!selection.IsEmpty)
            currentIndex = selection.InitialIndex;
        count = Math.Min(count, repo.Repo.ViewCommits.Count - firstRow);
        currentIndex = Math.Min(currentIndex, repo.Repo.ViewCommits.Count - 1);
        currentIndex = Math.Max(0, currentIndex);

        List<Text> rows = [];
        var branchTips = GetBranchTips(repo);

        var crc = repo.Repo.ViewCommits[currentIndex];
        var crb = repo.Repo.BranchByName[crc.BranchName];
        var isUncommitted = !repo.Repo.Status.IsOk;
        var isBranchDetached = crb.IsDetached;
        var markedId = diffMark.IdIn(repo.Path);
        Columns cw = ColumnWidths(repo, width);
        var isMergeDescriptions = config.ShowMergeDescriptions;

        // Branch? prevBranch = null;
        for (int i = firstRow; i < firstRow + count; i++)
        {
            var c = repo.Repo.ViewCommits[i];

            var isSelected = !selection.IsEmpty && i >= selection.I1 && i <= selection.I2;

            // Build row
            var graphText = new TextBuilder();
            WriteGraph(graphText, repo.Graph, i, cw.GraphWidth, hooverBranchName, i == hooverIndex);
            var markers = new TextBuilder();
            WriteDiffMarkOrStash(markers, c, markedId);
            WriteCheckoutMarker(markers, c, isUncommitted, isBranchDetached, isSelected, IsTipInOtherWorktree(repo, c));
            WriteAheadBehindMarker(markers, c);

            var text = new TextBuilder();
            WriteSubjectColumn(text, cw, c, crb, branchTips, isMergeDescriptions);
            WriteSid(text, cw, c);
            WriteAuthor(text, cw, c);
            WriteTime(text, cw, c);
            // The commit marked for a diff, from its mark to the end of the row, the graph left as
            // it is, so that it is found again among the others once there is one to diff it with,
            // and is not taken for the cursor, which the cursor's and a selection's highlights
            // below replace on their rows
            if (c.Id == markedId)
            {
                markers.Highlight(Color.MarkBg);
                text.Highlight(Color.MarkBg);
            }
            // The current commit, across the whole row, the graph too, so that the node it is on is
            // found without following the row across from the subject by eye. Not while a branch is
            // hoovered, since the keys then act on the branch, which the graph shows instead.
            if (i == currentIndex && hooverBranchName == "")
            {
                graphText.Highlight();
                markers.Highlight();
                text.Highlight();
            }
            if (isSelected && c.BranchPrimaryName == crb.PrimaryName)
                text.Select(); // Selected commit

            rows.Add(graphText.Add(markers).Add(text));
        }

        return rows;
    }

    Columns ColumnWidths(IRepoSnapshot repo, int width)
    {
        width++;
        int graphWidth = Math.Max(0, Math.Min(repo.Graph.Width, width - 20));

        // Normal columns when content width is wide enough
        int commitWidth = width - (graphWidth + markersWidth);
        int authorWidth = 15;
        int timeWidth = 17; // ' yyyy-MM-dd HH:mm', the year in full, since '26-03-10' reads as 26 March
        int sidWidth = StringExtensions.SidLength + 1; // With the space before it

        if (commitWidth < 70)
        { // Disabled sid, author and time if very narrow view
            sidWidth = 0;
            authorWidth = 0;
            timeWidth = 0;
        }
        else if (commitWidth < 100)
        { // Reducing sid, author and and time if narrow view
            sidWidth = 0;
            authorWidth = 10;
            timeWidth = 11; // ' yyyy-MM-dd', the date alone
        }
        else if (commitWidth < 110)
        { // Reducing  author and and time if narrow view
            authorWidth = 10;
            timeWidth = 11;
        }

        int subjectWidth = commitWidth - sidWidth - authorWidth - timeWidth;
        if (subjectWidth < 0)
        {
            subjectWidth = 0;
        }

        return new Columns(subjectWidth, sidWidth, authorWidth, timeWidth, graphWidth);
    }

    void WriteGraph(
        TextBuilder text,
        Graph graph,
        int index,
        int maxGraphWidth,
        string highlightBranchName,
        bool isHoverIndex
    )
    {
        text.Add(graphWriter.ToText(graph, index, maxGraphWidth, highlightBranchName, isHoverIndex));
    }

    // The commit marked for a diff, which takes the column over from a stash: the mark is there for
    // a moment and has to be seen, while the top bar still counts the stash
    static void WriteDiffMarkOrStash(TextBuilder text, Commit c, string markedId)
    {
        if (c.Id == markedId)
        {
            text.Color(Color.DiffMark, DiffMark.Marker);
            return;
        }
        if (c.HasStash)
        {
            text.White("ß");
            return;
        }

        text.Black(" ");
    }

    // The checkout column: which commit is checked out here ('●', or '*' when detached) and which
    // are checked out in other worktrees ('⌂'), so a worktree's commit stands out in the margin as
    // well as in its tip. A selection takes the column over.
    static void WriteCheckoutMarker(
        TextBuilder text,
        Commit c,
        bool isUncommitted,
        bool isBranchDetached,
        bool isSelected,
        bool isInOtherWorktree
    )
    {
        if (isSelected)
        {
            text.White("|");
            return;
        }
        if (c.IsDetached && c.IsCurrent && !isUncommitted || c.Id == Repo.UncommittedId && isBranchDetached)
        { // Detached head, so the is shown at the current commit
            text.White("*");
            return;
        }
        if (c.IsCurrent)
        { // No uncommitted changes, so the is shown at the current commit
            text.White("●");
            return;
        }
        if (isInOtherWorktree)
        {
            text.White(WorktreeRows.WorktreeMarker);
            return;
        }

        text.Black(" ");
    }

    // Whether the commit is the tip of a branch checked out in another worktree
    static bool IsTipInOtherWorktree(IRepoSnapshot repo, Commit c) =>
        c.BranchTips.Any(name =>
            repo.Repo.BranchByName.TryGetValue(name, out var branch) && repo.Repo.WorktreePathOf(branch) != ""
        );

    static void WriteAheadBehindMarker(TextBuilder text, Commit c)
    {
        if (c.IsAhead)
            text.BrightGreen("▲");
        else if (c.IsBehind)
            text.BrightBlue("▼");
        // A commit of the old version of a branch rewritten here has nothing to pull, so no marker
        else if (c.IsUncommitted)
            text.Yellow("©");
        else
            text.Black(" ");
    }

    static void WriteSubjectColumn(
        TextBuilder text,
        Columns cw,
        Commit c,
        Branch currentRowBranch,
        IReadOnlyDictionary<string, TextBuilder> branchTips,
        bool isMergeDescriptions
    )
    {
        Text subjectText = GetSubjectText(c, currentRowBranch, isMergeDescriptions);
        Text tagsText = GetTagsText(c);
        var tipsText = GetTipsText(c, branchTips);

        int columnWidth = cw.Subject;

        int subjectWidth = columnWidth;
        int tipsWidth = 0;
        int tagsWidth = 0;

        // Calculate subject, tips and tags widths
        if (columnWidth > 5 + 3 + 3)
        { // There is room for subject, tags and tips, check if shorten is needed
            if (subjectText.Length + tagsText.Length + tipsText.Length <= columnWidth)
            { // No need to shorten any of them, all fit
                tagsWidth = tagsText.Length;
                tipsWidth = tipsText.Length;
                subjectWidth = columnWidth - tagsWidth - tipsWidth;
            }
            else if (Math.Min(subjectText.Length, 25) + tagsText.Length + tipsText.Length <= columnWidth)
            { // Just shorten the subject a bit (will show enough)
                tagsWidth = tagsText.Length;
                tipsWidth = tipsText.Length;
                subjectWidth = columnWidth - tagsWidth - tipsWidth;
            }
            else
            { // Need to shorten tags and tips a bit too, but give tags and tips at least each 3 chars and max 20
                // (of their texts' lengths: the widths are still 0 here, which left them 6 together)
                subjectWidth = Math.Min(
                    columnWidth - 3 - 3,
                    columnWidth - Math.Min(tagsText.Length + tipsText.Length, 20)
                );
                int rest = (columnWidth - subjectWidth) / 2;
                tagsWidth = Math.Min(tagsText.Length, columnWidth - subjectWidth - rest);
                tipsWidth = columnWidth - subjectWidth - tagsWidth;
            }
        }

        WriteSubText(text, subjectText, subjectWidth);
        WriteSubText(text, tipsText, tipsWidth);
        WriteSubText(text, tagsText, tagsWidth);
    }

    static void WriteSubText(TextBuilder text, Text subText, int maxWidth)
    {
        if (maxWidth == 0)
        {
            return;
        }
        if (subText.Length <= maxWidth)
        {
            text.Add(subText.Subtext(0, maxWidth, true));
            return;
        }

        // Shorten and add a '┅' char
        text.Add(subText.Subtext(0, maxWidth - 1, true)).Dark("┅");
    }

    // The subject in the color of what the commit is: of the cursor's branch or another, not pushed,
    // not pulled, replaced ... A merge with a message below its subject, which only names the branch
    // merged, as the graph does, says the first line of that instead, after a mark, unless turned
    // off (Config.ShowMergeDescriptions, the key l)
    static Text GetSubjectText(Commit c, Branch currentRowBranch, bool isMergeDescriptions)
    {
        var text = new TextBuilder();
        var description = isMergeDescriptions ? CommitMessage.MergeDescription(c) : "";
        var subject = c.Subject;
        if (description != "")
        {
            text.Dark(MergeMarker);
            subject = description;
        }

        if (c.Id == Repo.EmptyRepoCommitId)
        {
            text.Dark(subject);
        }
        else if (c.IsConflicted)
        {
            text.BrightRed(subject);
        }
        else if (c.IsUncommitted)
        {
            text.BrightYellow(subject);
        }
        else if (c.IsAhead)
        {
            text.BrightGreen(subject);
        }
        else if (c.IsBehind)
        {
            text.BrightBlue(subject);
        }
        else if (c.IsReplaced)
        { // The old version of a branch rewritten here, which a force push replaces
            text.Dark(subject);
        }
        else if (c.Id == Repo.TruncatedLogCommitId)
        {
            text.Dark(subject);
        }
        else if (c.BranchPrimaryName == currentRowBranch.PrimaryName)
        {
            text.White(subject);
        }
        else
        {
            text.Dark(subject);
        }

        return text;
    }

    static Text GetTagsText(Commit c) =>
        c.Tags.Any() ? Text.Green($"[{string.Join("][", c.Tags.Select(t => t.Name))}]") : Text.Empty;

    static Text GetTipsText(Commit c, IReadOnlyDictionary<string, TextBuilder> branchTips) =>
        branchTips.ContainsKey(c.Id) ? Text.Add(branchTips[c.Id]) : Text.Empty;

    static void WriteSid(TextBuilder text, Columns cw, Commit c)
    {
        if (c.IsUncommitted)
        {
            text.Black(Txt(new string(' ', cw.Sid), cw.Sid));
            return;
        }
        text.Cyan(Txt(" " + c.Sid, cw.Sid));
    }

    static void WriteAuthor(TextBuilder text, Columns cw, Commit c)
    {
        var txt = Txt(" " + c.Author, cw.Author);
        text.Dark(txt);
    }

    static void WriteTime(TextBuilder text, Columns cw, Commit c)
    {
        var txt = Txt(" " + c.AuthorTime.ToString("yyyy-MM-dd HH:mm"), cw.Time);
        text.Dark(txt);
    }

    // A column of the row, cut or padded to its width in terminal columns, so that an author named
    // in Chinese or Japanese does not move the time column after it
    static string Txt(string text, int width) => TextWidth.Fit(text, width);

    IReadOnlyDictionary<string, TextBuilder> GetBranchTips(IRepoSnapshot repo)
    {
        var branchTips = new Dictionary<string, TextBuilder>();

        foreach (var b in repo.Repo.ViewBranches)
        {
            if (!branchTips.TryGetValue(b.TipId, out var tipText))
            { //  Commit has no tip yet, crating tip text
                tipText = new TextBuilder();
            }

            if (b.AmbiguousTipId != "")
            { // The branch has an ambiguous tip id as well, add that
                if (!branchTips.TryGetValue(b.AmbiguousTipId, out var ambiguousTipText))
                {
                    ambiguousTipText = new TextBuilder();
                }

                ambiguousTipText.White("(~").Dark("ambiguous").White(")");
                branchTips[b.AmbiguousTipId] = ambiguousTipText;
            }

            string branchName = b.ShortNiceUniqueName();
            var color = branchColorService.GetColor(repo.Repo, b);

            // The current branch is marked '●', and a branch checked out in another worktree '⌂',
            // the folder it lives in — the same glyph the top bar counts the other worktrees with
            var marker =
                b.IsCurrent ? "● "
                : repo.Repo.WorktreePathOf(b) != "" ? $"{WorktreeRows.WorktreeMarker} "
                : "";

            if (b.IsGitBranch)
            {
                if (b.IsRemote)
                {
                    if (b.LocalName != "")
                    {
                        var local = repo.Repo.ViewBranches.First(bb => bb.Name == b.LocalName);
                        if (local.TipId == b.TipId)
                        {
                            // Both local and remote tips on same commit, combine them
                            if (local.IsCurrent)
                            {
                                tipText.Color(color, $"(^)(").White("● ").Color(color, $"{branchName})");
                            }
                            else if (marker != "")
                            {
                                tipText.Color(color, $"(^)(").White(marker).Color(color, $"{branchName})");
                            }
                            else
                            {
                                tipText.Color(color, $"(^)({branchName})");
                            }
                        }
                        else
                        { // Remote and local on different commits, (local branch will add itself)
                            tipText.Color(color, $"(^/{branchName})");
                        }
                    }
                    else
                    { // Only remote, no local branch
                        tipText.Color(color, $"(^/{branchName})");
                    }
                }
                if (!b.IsRemote)
                {
                    if (b.RemoteName != "")
                    {
                        var remote = repo.Repo.ViewBranches.First(bb => bb.Name == b.RemoteName);
                        if (remote.TipId == b.TipId)
                        { // Both local and remote tips on same commit, handled by the remote branch
                            continue;
                        }
                        else
                        { // Local branch on different commit as remote, remote will add itself
                            if (marker != "")
                            {
                                tipText.Color(color, $"(").White(marker).Color(color, $"{branchName})");
                            }
                            else
                            {
                                tipText.Color(color, $"({branchName})");
                            }
                        }
                    }
                    else if (repo.Repo.MergedOnOrigin.ContainsKey(b.Name))
                    { // Only local, origin's deleted once it was squash merged or rebase merged there
                        tipText.Color(color, "(").White(marker).Green("✓ ").Color(color, $"{branchName})");
                    }
                    else
                    { // Only local branch (no remote branch)
                        if (marker != "")
                        {
                            tipText.Color(color, $"(").White(marker).Color(color, $"{branchName})");
                        }
                        else
                        {
                            tipText.Color(color, $"({branchName})");
                        }
                    }
                }
            }
            else if (b.PullMergeParentBranchName != "")
            {
                tipText.Color(color, "(").Dark(branchName).Color(color, ")");
            }
            else
            {
                tipText.Color(color, "(~").Dark(branchName).Color(color, ")");
            }

            branchTips[b.TipId] = tipText;
        }

        return branchTips;
    }
}
