using System.Text.RegularExpressions;
using gmd.Server;

namespace gmd.Cui.Common.Domain;

// What a commit's message says below its subject, for the places that show a line of it: the log,
// for a merge, and the web log
static class CommitMessage
{
    static readonly Regex Trailer = new(
        @"^(Co-Authored-By|Signed-off-by|Reviewed-by|Acked-by|Claude-Session|Change-Id): ",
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
    // already. A list's mark is left out, and so is a heading, as the release notes a release's
    // merge has start with ('### New'). Empty for a commit that is no merge, and for a merge with a
    // subject alone.
    public static string MergeDescription(Commit c)
    {
        if (c.ParentIds.Count < 2 || c.IsUncommitted)
            return "";

        List<string> lines = [];
        foreach (var line in c.Message.Split('\n').Skip(1).Select(l => l.Trim()))
        {
            var isText = line != "" && !IsTrailer(line) && !Heading.IsMatch(line);
            if (lines.Count == 0 && !isText)
                continue; // Not reached the text yet
            if (!isText || lines.Count > 0 && ListMark.IsMatch(line))
                break; // The paragraph or the list item ended
            lines.Add(line);
        }

        return ListMark.Replace(string.Join(' ', lines), "");
    }

    static readonly Regex Heading = new(@"^#+ ", RegexOptions.Compiled);
    static readonly Regex ListMark = new(@"^[-*] +", RegexOptions.Compiled);
}
