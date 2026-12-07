using gmd.Server;

namespace gmd.Cui.RepoView.Model;

// The words the push and pull commands and what is said of rewritten branches (ForcePushes,
// RewrittenHere) share: branch names and commits as a status line or a question names them. Plain
// functions of what they are given.
static class BranchTexts
{
    // Up to three names, which is what fits a status line, and otherwise how many
    public static string Names(IEnumerable<string> names)
    {
        var list = names.ToList();
        return list.Count <= 3 ? string.Join(", ", list.Select(n => $"'{n}'")) : $"{list.Count} branches";
    }

    public static string Commits(int count) => count == 1 ? "1 commit" : $"{count} commits";

    // The subject of a commit listed by its id, and nothing for one the repo does not have
    public static string SubjectOf(Repo repo, string id) => repo.CommitById.TryGetValue(id, out var c) ? c.Subject : "";
}
