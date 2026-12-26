namespace gmdTest.Utils;

[TestClass]
public class CommandLineTest
{
    // The folder of '-d <path>'
    [TestMethod]
    [DataRow(new[] { "-d", "/repo" }, "/repo")]
    [DataRow(new[] { "-d" }, null)]
    [DataRow(new[] { "-d", "-m" }, null)]
    [DataRow(new[] { "-m", "-d", "/repo" }, "/repo")]
    public void TestOptionValue(string[] args, string? expected)
    {
        Assert.AreEqual(expected, CommandLine.OptionValue(args, "-d"));
    }

    [TestMethod]
    public void TestHasOptions()
    {
        Assert.IsTrue(CommandLine.HasOptions(["-d", "/repo", "-h"], "--help", "-h"));
        Assert.IsFalse(CommandLine.HasOptions(["-d", "/repo"], "--help", "-h"));
    }
}
