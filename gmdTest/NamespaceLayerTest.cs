using gmdTest.Fixtures;

namespace gmdTest;

// The top-level namespaces of gmd are its layers, and each uses only those below it, so there is no
// cycle between them: the namespace 'gmd' itself (Program, the composition root, and ProgramCommands,
// the command line) is on top and may use them all, gmd.Utils is at the bottom and uses none.
//
// Checked in the compiled code (TypeUses), as GitNamespaceTest checks the git layer. Not all is
// seen there, a constant above all, which is compiled into its user: the version numbers are in Build
// for this.
[TestClass]
public class NamespaceLayerTest
{
    // What each layer may use, besides itself
    static readonly IReadOnlyDictionary<string, string[]> Allowed = new Dictionary<string, string[]>
    {
        ["gmd.Cui"] = ["gmd.Server", "gmd.Git", "gmd.Installation", "gmd.Common", "gmd.Utils"],
        ["gmd.Server"] = ["gmd.Git", "gmd.Common", "gmd.Utils"],
        ["gmd.Installation"] = ["gmd.Common", "gmd.Utils"],
        ["gmd.Common"] = ["gmd.Utils"],
        ["gmd.Git"] = ["gmd.Utils"],
        ["gmd.Utils"] = [],
    };

    [TestMethod]
    public void TestEachLayerUsesOnlyTheLayersBelowIt()
    {
        var uses = Allowed
            .SelectMany(layer =>
                TypeUses.Of(TypeUses.In(layer.Key)).Where(u => IsForbidden(u.Used, layer.Key, layer.Value))
            )
            .Select(TypeUses.Describe)
            .Distinct()
            .Order()
            .ToList();

        Assert.AreEqual("", string.Join("\n", uses));
    }

    // The repo config is a file in the git dir, which GitDir finds: all that Common uses of the git layer
    static readonly Type[] GitDirTypes = [typeof(gmd.Git.GitDir), typeof(gmd.Git.GitDirInfo)];

    // A type of gmd's own, in neither the layer nor one of those it may use
    static bool IsForbidden(Type type, string layer, string[] allowed) =>
        !type.IsGenericParameter
        && !(layer == "gmd.Common" && GitDirTypes.Contains(type))
        && type.Assembly == typeof(gmd.Utils.Result).Assembly
        && type.Namespace != null
        && !TypeUses.IsIn(type, layer)
        && !allowed.Any(ns => TypeUses.IsIn(type, ns));
}
