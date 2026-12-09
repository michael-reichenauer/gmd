using gmdTest.Fixtures;

namespace gmdTest.Cui.Common;

// What the features of the UI share is six namespaces, each using only those below it, so there is
// no cycle between them: on top what knows gmd's repo model (Domain) and the file and folder
// browsers (Browse), then the toolkit itself (gmd.Cui.Common: the application, the dialogs, the
// menus, the status line), then the list of rows (Content) and the code grammars (Code) beside each
// other, and at the bottom styled text and the colors (Drawing).
//
// A type of gmd.Cui.Common is in scope in the five below it without a using, being in their parent
// namespace, so the compiler says nothing of a use in the wrong direction, and this test does.
// Checked in the compiled code (TypeUses), as RepoViewLayerTest checks the log view's namespaces.
[TestClass]
public class CommonLayerTest
{
    const string Toolkit = "gmd.Cui.Common";
    const string Domain = "gmd.Cui.Common.Domain";
    const string Browse = "gmd.Cui.Common.Browse";
    const string Content = "gmd.Cui.Common.Content";
    const string Code = "gmd.Cui.Common.Code";
    const string Drawing = "gmd.Cui.Common.Drawing";

    // What each namespace may use of the others, besides itself
    static readonly IReadOnlyDictionary<string, string[]> Allowed = new Dictionary<string, string[]>
    {
        [Browse] = [Domain, Toolkit, Content, Code, Drawing],
        [Domain] = [Toolkit, Content, Code, Drawing],
        [Toolkit] = [Content, Code, Drawing],
        [Content] = [Drawing],
        [Code] = [Drawing],
        [Drawing] = [],
    };

    // The namespaces that may know the repo: the server's model and the git layer's value types
    static readonly string[] KnowsTheRepo = [Domain, Browse];

    [TestMethod]
    public void TestEachNamespaceUsesOnlyThoseBelowIt()
    {
        var types = TypeUses.In(Toolkit).ToList();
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

    // The toolkit and what is below it draw and ask, for any app: nothing of the server or of git
    [TestMethod]
    public void TestOnlyDomainAndBrowseKnowTheRepo()
    {
        var types = TypeUses.In(Toolkit).Where(t => !KnowsTheRepo.Contains(t.Namespace)).ToList();

        var uses = TypeUses
            .Of(types)
            .Where(u => TypeUses.IsIn(u.Used, "gmd.Server") || TypeUses.IsIn(u.Used, "gmd.Git"))
            .Select(TypeUses.Describe)
            .Distinct()
            .Order()
            .ToList();

        Assert.AreEqual("", string.Join("\n", uses));
    }

    // A type of these namespaces, in neither the namespace using it nor one of those it may use; a
    // namespace not listed above, a new one, may use none until it is given its place there
    static bool IsForbidden(string by, Type used) =>
        used.Namespace != null
        && TypeUses.IsIn(used, Toolkit)
        && used.Namespace != by
        && !(Allowed.TryGetValue(by, out var allowed) && allowed.Contains(used.Namespace));
}
