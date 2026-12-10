using gmd.Cui.Common;

namespace gmdTest.Cui.Common;

[TestClass]
public class ChoiceRowTest
{
    static readonly ChoiceRow Row = new("Colors:", ["auto", "dark", "light", "16"]);

    [TestMethod]
    public void TestTheRowShowsEveryOptionWithThePickedOneMarked()
    {
        Assert.AreEqual("Colors: ◙ auto  □ dark  □ light  □ 16", Row.Text(0));
        Assert.AreEqual("Colors: □ auto  □ dark  ◙ light  □ 16", Row.Text(2));
        Assert.AreEqual(Row.Text(0).Length, Row.Width);
    }

    // Space steps through the options in turn, and from the last back to the first
    [TestMethod]
    public void TestNextIsTheOptionAfterAndTheFirstAfterTheLast()
    {
        Assert.AreEqual(1, Row.Next(0));
        Assert.AreEqual(3, Row.Next(2));
        Assert.AreEqual(0, Row.Next(3));
    }

    // A setting that is none of the options, typed into the config file by hand, starts on the first
    [TestMethod]
    public void TestIndexOfAnUnknownOptionIsTheFirst()
    {
        Assert.AreEqual(2, Row.IndexOf("light"));
        Assert.AreEqual(0, Row.IndexOf("purple"));
    }

    // A click picks the option it is on, its mark included, and nothing on the label or between two
    [TestMethod]
    public void TestOptionAtIsTheOptionDrawnAtTheColumn()
    {
        //          0         1         2         3
        //          0123456789012345678901234567890123456
        var text = "Colors: ◙ auto  □ dark  □ light  □ 16";
        Assert.AreEqual(text, Row.Text(0));

        Assert.IsNull(Row.OptionAt(0));
        Assert.IsNull(Row.OptionAt(7));
        Assert.AreEqual(0, Row.OptionAt(8));
        Assert.AreEqual(0, Row.OptionAt(13));
        Assert.IsNull(Row.OptionAt(14));
        Assert.IsNull(Row.OptionAt(15));
        Assert.AreEqual(1, Row.OptionAt(16));
        Assert.AreEqual(2, Row.OptionAt(30));
        Assert.AreEqual(3, Row.OptionAt(33));
        Assert.AreEqual(3, Row.OptionAt(36));
        Assert.IsNull(Row.OptionAt(37));
    }
}
