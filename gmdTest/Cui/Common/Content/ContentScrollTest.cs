using gmd.Cui.Common.Content;

namespace gmdTest.Cui.Common.Content;

// Where a ContentView is scrolled to, i.e. the first shown row and the row the cursor is on. The
// view is 10 rows high in most of these, with 100 rows of content, so the numbers are easy to
// follow. The height is that of the content, i.e. less a top border, which ContentView takes off
// (see ContentViewTest for a bordered view).
[TestClass]
public class ContentScrollTest
{
    [TestMethod]
    public void TestEmptyToStartWith()
    {
        var scroll = NewScroll(0);

        Assert.AreEqual(0, scroll.FirstIndex);
        Assert.AreEqual(0, scroll.CurrentIndex);
        Assert.AreEqual(0, scroll.TotalCount);
    }

    [TestMethod]
    public void TestMoveDownMovesTheCursorOnly()
    {
        var scroll = NewScroll(100);

        Assert.IsTrue(scroll.Move(1));

        Assert.AreEqual(1, scroll.CurrentIndex);
        Assert.AreEqual(0, scroll.FirstIndex);
    }

    // No move needs no redraw, which is what the returned bool tells the view.
    [TestMethod]
    public void TestMoveUpAtTopIsNoMove()
    {
        var scroll = NewScroll(100);

        Assert.IsFalse(scroll.Move(-1));

        Assert.AreEqual(0, scroll.CurrentIndex);
    }

    [TestMethod]
    public void TestMoveStopsAtLastRow()
    {
        var scroll = NewScroll(100);

        Assert.IsTrue(scroll.Move(1000));

        Assert.AreEqual(99, scroll.CurrentIndex);
        Assert.AreEqual(90, scroll.FirstIndex); // The last row is drawn at the bottom of the view
        Assert.IsFalse(scroll.Move(1));
    }

    [TestMethod]
    public void TestMoveDownPastTheViewScrollsOneRow()
    {
        var scroll = NewScroll(100);

        Assert.IsTrue(scroll.Move(10)); // The view shows rows 0-9, so row 10 is one row below it

        Assert.AreEqual(10, scroll.CurrentIndex);
        Assert.AreEqual(1, scroll.FirstIndex);
    }

    [TestMethod]
    public void TestMoveUpPastTheViewScrollsToTheCursor()
    {
        var scroll = NewScroll(100);
        scroll.Move(50);
        Assert.AreEqual(41, scroll.FirstIndex);

        Assert.IsTrue(scroll.Move(-20));

        Assert.AreEqual(30, scroll.CurrentIndex);
        Assert.AreEqual(30, scroll.FirstIndex); // The cursor row is now the top row of the view
    }

    [TestMethod]
    public void TestMoveOnEmptyContentIsNoMove()
    {
        var scroll = NewScroll(0);

        Assert.IsFalse(scroll.Move(1));
        Assert.IsFalse(scroll.Scroll(1));
    }

    [TestMethod]
    public void TestCurrentIndexChangeIsRaisedOnEveryChangeOfTheCursorRow()
    {
        var scroll = NewScroll(100);
        var count = 0;
        scroll.CurrentIndexChange += () => count++;

        scroll.Move(1);
        scroll.Move(1);
        scroll.Move(-1000); // Reaches the top
        scroll.Move(-1); // Already at the top, so the cursor row does not change
        scroll.SetCurrentIndex(5);
        scroll.SetCurrentIndex(5); // Same row again

        Assert.AreEqual(4, count);
    }

    [TestMethod]
    public void TestScrollTakesTheCursorWithIt()
    {
        var scroll = NewScroll(100);

        Assert.IsTrue(scroll.Scroll(5));

        Assert.AreEqual(5, scroll.FirstIndex);
        Assert.AreEqual(5, scroll.CurrentIndex);
    }

    [TestMethod]
    public void TestScrollStopsWithTheLastRowAtTheBottomOfTheView()
    {
        var scroll = NewScroll(100);

        Assert.IsTrue(scroll.Scroll(1000));

        Assert.AreEqual(90, scroll.FirstIndex);
        Assert.AreEqual(90, scroll.CurrentIndex);
        Assert.IsFalse(scroll.Scroll(1));
    }

    [TestMethod]
    public void TestScrollUpAtTopIsNoScroll()
    {
        var scroll = NewScroll(100);

        Assert.IsFalse(scroll.Scroll(-1));

        Assert.AreEqual(0, scroll.FirstIndex);
    }

    // The margin is what makes a row count as shown, and it is applied to both ends, so in a view
    // that is only twice the margin high, the one row in the middle of it is all that counts as
    // shown. A short view therefore scrolls on almost every call.
    [TestMethod]
    public void TestScrollToShowIndexDoesNothingWhenTheIndexIsAlreadyShown()
    {
        var scroll = NewScroll(100);

        Assert.IsFalse(scroll.ScrollToShowIndex(5));

        Assert.AreEqual(0, scroll.FirstIndex);
    }

    [TestMethod]
    public void TestScrollToShowIndexPutsTheIndexFiveRowsFromTheTop()
    {
        var scroll = NewScroll(100);

        Assert.IsTrue(scroll.ScrollToShowIndex(50));

        Assert.AreEqual(45, scroll.FirstIndex);
        Assert.AreEqual(45, scroll.CurrentIndex);
    }

    // Content that shrank to before the first row shown is shown to its end as a full view, with the
    // cursor on its last row: it showed the three last rows at the top of an empty view
    [TestMethod]
    public void TestMoveToEndOfContentFillsTheView()
    {
        var scroll = NewScroll(100);
        scroll.Scroll(80);
        scroll.SetTotalCount(50);

        scroll.MoveToEndOfContent();

        Assert.AreEqual(40, scroll.FirstIndex);
        Assert.AreEqual(49, scroll.CurrentIndex);
    }

    [TestMethod]
    public void TestMoveToEndOfContentShorterThanTheViewShowsItAll()
    {
        var scroll = NewScroll(100);
        scroll.Scroll(80);
        scroll.SetTotalCount(5);

        scroll.MoveToEndOfContent();

        Assert.AreEqual(0, scroll.FirstIndex);
        Assert.AreEqual(4, scroll.CurrentIndex);
    }

    [TestMethod]
    public void TestNoScrollbarWhenAllRowsFitInTheView()
    {
        var scroll = NewScroll(10);

        Assert.AreEqual((0, -1), scroll.GetVerticalScrollbarIndexes()); // Ends before it starts
    }

    [TestMethod]
    public void TestScrollbarMovesWithTheFirstShownRow()
    {
        var scroll = NewScroll(100);

        Assert.AreEqual((0, 1), scroll.GetVerticalScrollbarIndexes());

        scroll.Scroll(40);
        Assert.AreEqual((4, 5), scroll.GetVerticalScrollbarIndexes());

        scroll.Scroll(1000); // The last row is now the bottom row of the view
        Assert.AreEqual((8, 9), scroll.GetVerticalScrollbarIndexes());
    }

    // One row more than fits is a row to scroll to, and the only case where a scrollbar is shown
    [TestMethod]
    public void TestScrollbarWhenOneRowDoesNotFit()
    {
        var scroll = NewScroll(11);
        Assert.AreNotEqual((0, -1), scroll.GetVerticalScrollbarIndexes());

        Assert.IsTrue(scroll.Scroll(1));

        Assert.AreEqual(1, scroll.FirstIndex);
        Assert.IsFalse(scroll.Scroll(1)); // The last row is now the bottom row of the view
    }

    // A line kept on its row of the view after the rows were made anew, e.g. with more context
    // around it: the rows scroll to put it there, as far as the first and the last rows let them
    [TestMethod]
    public void TestShowIndexAtPutsTheCursorOnThatRowOfTheView()
    {
        var scroll = NewScroll(100);

        scroll.ShowIndexAt(50, 3);
        Assert.AreEqual(47, scroll.FirstIndex);
        Assert.AreEqual(50, scroll.CurrentIndex);

        scroll.ShowIndexAt(2, 5);
        Assert.AreEqual(0, scroll.FirstIndex, "No rows above the first");
        Assert.AreEqual(2, scroll.CurrentIndex);

        scroll.ShowIndexAt(98, 2);
        Assert.AreEqual(90, scroll.FirstIndex, "No blank rows below the last");
        Assert.AreEqual(98, scroll.CurrentIndex);

        var few = NewScroll(4);
        few.ShowIndexAt(3, 1);
        Assert.AreEqual(0, few.FirstIndex, "Fewer rows than the view");
    }

    static ContentScroll NewScroll(int totalCount, int height = 10)
    {
        var scroll = new ContentScroll(() => height);
        scroll.SetTotalCount(totalCount);
        return scroll;
    }
}
