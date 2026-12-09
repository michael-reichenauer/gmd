using gmd.Cui.Common.Drawing;

namespace gmdTest.Cui.Common.Drawing;

[TestClass]
public class LineWordsTest
{
    // The runs of a side as text with the changed ones in brackets
    static string Marked(IReadOnlyList<WordRun> runs) =>
        string.Concat(runs.Select(r => r.IsChanged ? $"[{r.Text}]" : r.Text));

    // A script written without spaces between its words, e.g. Chinese and Japanese, is compared a
    // character at a time: a run of it was one word, so a character changed changed it all, the lines
    // were not alike, and nothing was marked, where the character diff marked the character
    [TestMethod]
    public void TestAScriptWithoutSpacesIsComparedByCharacter()
    {
        var chinese = LineWords.Of("// 这是一个测试用的注释", "// 这是一个考试用的注释");
        Assert.AreEqual("// 这是一个[测]试用的注释", Marked(chinese.Left));
        Assert.AreEqual("// 这是一个[考]试用的注释", Marked(chinese.Right));
        Assert.IsTrue(chinese.IsAlike, $"Most of it is the same: {chinese.Likeness}");

        var japanese = LineWords.Of("テストです", "テストでした");
        Assert.AreEqual("テストで[す]", Marked(japanese.Left));
        Assert.AreEqual("テストで[した]", Marked(japanese.Right));
    }

    // A character of two UTF-16 units, an emoji say, and a letter with its accent, are one piece: the
    // halves of an emoji were apart, the one kept unchanged and the other changed, drawn as '��'
    [TestMethod]
    public void TestACharacterIsNeverSplit()
    {
        var emoji = LineWords.Of("ok 👍 done", "ok 👎 done");
        Assert.AreEqual("ok [👍] done", Marked(emoji.Left));
        Assert.AreEqual("ok [👎] done", Marked(emoji.Right));

        var accent = LineWords.Of("café au lait", "cafe au lait");
        Assert.AreEqual("[café] au lait", Marked(accent.Left));
        Assert.AreEqual("[cafe] au lait", Marked(accent.Right));
    }

    // A minified line, all of it one piece after another, marks the one value changed in it, the rest
    // a run each side of it. Made a piece at a time by copying the run whole, 200 KB took 0.7 s.
    [TestMethod]
    public void TestALongLineMarksItsOneChange()
    {
        var left = string.Concat(Enumerable.Range(0, 10000).Select(i => $"a{i}:b({i}),"));
        var right = left.Replace("a5000:b(5000)", "a5000:c(5000)");

        var words = LineWords.Of(left, right);

        Assert.AreEqual(3, words.Right.Count);
        Assert.AreEqual(new WordRun("c", true), words.Right[1]);
        Assert.AreEqual(right, string.Concat(words.Right.Select(r => r.Text)));
    }

    // A word changed is marked whole, where the character diff marked the letters the two words do
    // not share, 'co' and 'st' of 'const' against 'readonly'
    [TestMethod]
    public void TestAChangedWordIsMarkedWhole()
    {
        var words = LineWords.Of("    const decimal rate;", "    readonly decimal rate;");

        Assert.AreEqual("    [const] decimal rate;", Marked(words.Left));
        Assert.AreEqual("    [readonly] decimal rate;", Marked(words.Right));
    }

    // Punctuation is a piece of its own, so a call wrapped around an expression marks the call alone
    [TestMethod]
    public void TestPunctuationIsAPieceOfItsOwn()
    {
        var words = LineWords.Of("return sum + sum * VatRate;", "return Math.Round(sum + sum * vatRate, 2);");

        Assert.AreEqual("return sum + sum * [VatRate];", Marked(words.Left));
        Assert.AreEqual("return [Math.Round(]sum + sum * [vatRate, 2)];", Marked(words.Right));
        Assert.IsTrue(words.IsAlike, $"Most of it is the same: {words.Likeness}");
    }

    // The differ may match a space in one place as well as another, which split a change in two
    // around a space and marked a space before it: a space between two changes is part of them, and
    // a change starts and ends with a word, unless it is a change of space alone
    [TestMethod]
    public void TestAChangeIsMarkedAsOneRunOfWords()
    {
        var words = LineWords.Of("return sum * VatRate;", "return sum * vatRate, 2);");

        Assert.AreEqual("return sum * [VatRate];", Marked(words.Left));
        Assert.AreEqual("return sum * [vatRate, 2)];", Marked(words.Right));
        Assert.AreEqual(
            "[if (]customer.IsMember[)]",
            Marked(LineWords.Of("if (customer.IsMember)", "return customer.IsMember ? 0.05m : 0m;").Left)
        );
    }

    // Lines that share little are not alike, and their words are not worth marking
    [TestMethod]
    public void TestLinesThatShareLittleAreNotAlike()
    {
        var words = LineWords.Of("return customer.IsMember ? 0.05m : 0m;", "if (customer.IsGold)");

        Assert.IsFalse(words.IsAlike, $"Too little is the same: {words.Likeness}");
    }

    [TestMethod]
    public void TestTheSameLinesAreWhollyAlike()
    {
        var words = LineWords.Of("same", "same");

        Assert.AreEqual(1, words.Likeness);
        Assert.AreEqual("same", Marked(words.Left));
    }

    // Space between words that differs is a change, unless whitespace is ignored, which also leaves it
    // out of the likeness
    [TestMethod]
    public void TestSpaceThatDiffersIsAChangeUnlessIgnored()
    {
        Assert.AreEqual("a[  ]b", Marked(LineWords.Of("a  b", "a b").Left));
        Assert.AreEqual("a  b", Marked(LineWords.Of("a  b", "a b", isIgnoreWhitespace: true).Left));
        Assert.AreEqual("a+b", Marked(LineWords.Of("a+b", "a + b", isIgnoreWhitespace: true).Left));
        Assert.AreEqual("a + b", Marked(LineWords.Of("a+b", "a + b", isIgnoreWhitespace: true).Right));
    }

    [TestMethod]
    public void TestEmptyLinesAreAlike()
    {
        Assert.IsTrue(LineWords.Of("", "").IsAlike);
    }
}
