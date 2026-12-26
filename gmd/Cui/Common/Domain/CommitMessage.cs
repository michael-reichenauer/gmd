using System.Text.RegularExpressions;
using gmd.Server;

namespace gmd.Cui.Common.Domain;

// What a commit's message says below its subject, for the places that show a line of it: the log,
// for a merge, and the web log
static class CommitMessage
{
    // The trailers known by name, and any other of the usual shape, words joined by hyphens, e.g.
    // 'Approved-by: ...'; one word and a colon is as often text, 'Note: ...'
    static readonly Regex Trailer = new(
        @"^(Co-Authored-By|Signed-off-by|Reviewed-by|Acked-by|Claude-Session|Change-Id|Fixes|Closes|[A-Za-z]+(-[A-Za-z]+)+): "
            + "|^See merge request ",
        RegexOptions.Compiled | RegexOptions.IgnoreCase
    );

    // A line that is about the commit rather than of its text, e.g. 'Co-Authored-By: ...'
    public static bool IsTrailer(string line) => Trailer.IsMatch(line);

    // The lines of the message below its subject that say something: trimmed, with no blank lines
    // and no trailers
    public static IEnumerable<string> BodyLines(Commit c) =>
        c.Message.Split('\n').Skip(1).Select(l => l.Trim()).Where(l => l != "" && !IsTrailer(l));

    // What a merge commit is of, the first paragraph or list item of its message below the subject,
    // on one line, whose 'Merge branch 'x' into dev' only names the branch, which the graph shows
    // already. A list's mark is left out. Empty for a commit that is no merge, and for a merge with
    // a subject alone, and for a merge whose subject is written by hand, which says what the merge is
    // of itself: only a subject of the kind git and the hosting services write is replaced.
    //
    // What is passed over on the way to it: a subject that goes on in a second line, i.e. a line right
    // below the first that is no list item; a heading, as the release notes that a release's merge
    // has start with ('### New'), and git's own comments, '# Conflicts:'; the trailers; and the line
    // 'git merge --log' heads its list of the merged commits with, '* dev:', each line below it being
    // a commit's subject, so only the first is taken. The files that conflicted, which an older git
    // lists with no '#', are no description.
    public static string MergeDescription(Commit c)
    {
        if (c.ParentIds.Count < 2 || c.IsUncommitted || !BranchNamingSubject.IsMatch(c.Subject))
            return "";

        var messageLines = c.Message.Split('\n').Select(l => l.Trim()).ToList();
        var first = 1;
        while (first < messageLines.Count && messageLines[first] != "" && !ListMark.IsMatch(messageLines[first]))
            first++; // The subject, going on

        List<string> lines = [];
        var isOneLine = false;
        foreach (var line in messageLines.Skip(first))
        {
            var isText = line != "" && !IsTrailer(line) && !line.StartsWith('#');
            if (lines.Count == 0 && !isText)
                continue; // Not reached the text yet
            if (lines.Count == 0 && line == "Conflicts:")
                return "";
            if (lines.Count == 0 && !isOneLine && LogHeader.IsMatch(line))
            {
                isOneLine = true;
                continue;
            }
            if (!isText || lines.Count > 0 && (isOneLine || ListMark.IsMatch(line)))
                break; // The paragraph or the list item ended
            lines.Add(line);
        }

        var text = ListMark.Replace(string.Join(' ', lines), "");
        return Whitespace.Replace(text, " ");
    }

    // A merge's subject as git writes it, "Merge branch 'x' into dev", "Merge remote-tracking branch
    // 'origin/x'", "Merge tag 'v1'", "Merge commit '<sha>'", and as GitHub, GitLab and Bitbucket do,
    // "Merge pull request #1 from x/y", "Merge branch 'x' into 'main'", "Merged in x (pull request
    // #1)", and one written the same way by hand, "Merge x into y": it names what was merged, no more
    static readonly Regex BranchNamingSubject = new(
        @"^Merge (branch|branches|remote-tracking branch|remote-tracking branches|pull request|tag|commit) "
            + @"|^Merge \S+ into \S+"
            + @"|^Merged in \S+ \(pull request #\d+\)",
        RegexOptions.Compiled
    );
    static readonly Regex ListMark = new(@"^[-*] +", RegexOptions.Compiled);
    static readonly Regex LogHeader = new(@"^\* .+:$", RegexOptions.Compiled);
    static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled);
}
