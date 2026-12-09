using gmdTest.Fixtures;

namespace gmdTest.Cui.RepoView;

// The log view is four namespaces, each using only those below it, so there is no cycle between them:
// the view itself (gmd.Cui.RepoView: RepoView, its input, its writer) on top, then its menus, then the
// commands they and the keys run, with the view as the commands and the menus see it (ICommandView),
// and at the bottom the model, what they all decide and say with (IRepoSnapshot).
//
// A type of the view is in scope in the three below it without a using, being in their parent
// namespace, so the compiler says nothing of a use in the wrong direction, and this test does.
// Checked in the compiled code (TypeUses), as NamespaceLayerTest checks the top-level namespaces.
[TestClass]
public class RepoViewLayerTest
{
    const string View = "gmd.Cui.RepoView";
    const string Menus = "gmd.Cui.RepoView.Menus";
    const string Commands = "gmd.Cui.RepoView.Commands";
    const string Model = "gmd.Cui.RepoView.Model";

    // What each namespace may use of the log view, besides itself
    static readonly IReadOnlyDictionary<string, string[]> Allowed = new Dictionary<string, string[]>
    {
        [View] = [Menus, Commands, Model],
        [Menus] = [Commands, Model],
        [Commands] = [Model],
        [Model] = [],
    };

    [TestMethod]
    public void TestEachNamespaceUsesOnlyThoseBelowIt()
    {
        var types = TypeUses.In(View).ToList();
        foreach (var ns in Allowed.Keys)
        {
            Assert.IsTrue(types.Any(t => t.Namespace == ns), $"The scan found no type in {ns}");
        }

        var uses = TypeUses
            .Of(types)
            .Where(u => IsForbidden(u.By.Namespace!, u.Used))
            .Select(TypeUses.Describe)
            .Distinct()
            .Order()
            .ToList();

        Assert.AreEqual("", string.Join("\n", uses));
    }

    // A type of the log view's, in neither the namespace using it nor one of those it may use; a
    // namespace not listed above, a new one, may use none until it is given its place there
    static bool IsForbidden(string by, Type used) =>
        used.Namespace != null
        && TypeUses.IsIn(used, View)
        && used.Namespace != by
        && !(Allowed.TryGetValue(by, out var allowed) && allowed.Contains(used.Namespace));
}
