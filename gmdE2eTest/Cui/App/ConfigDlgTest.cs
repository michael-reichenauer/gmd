using gmdE2eTest.Fixtures;

namespace gmdE2eTest.Cui.App;

// The Config dialog, from the repo menu
//
// What every end-to-end test must keep doing is at the top of gmdE2eTest/TestSetup.cs.
[TestClass]
public class ConfigDlgTest
{
    // Colors is a row of its options, which Space steps through as it ticks the boxes around it, and
    // the arrow keys move past as they do past a box. It was a drop-down list, which opened as the
    // arrows reached it and kept them, so that only Tab got out of it. OK saves the option picked.
    [TestMethod]
    public async Task TestSpaceStepsThroughColorsAndTheArrowsMovePastIt()
    {
        using var repo = await E2eRepo.CreateAsync();
        var home = TempHome.Create(); // The session's from here on, deleted with it
        using var gmd = TmuxSession.StartGmd(home, repo.Path);
        gmd.WaitFor("Initial");
        OpenConfig(gmd);
        var (x, y) = TmuxSession.PositionOf(gmd.WaitFor("Colors: □ auto  □ dark  □ light  ◙ 16"), "Colors:");

        // A click on its name gives the row the focus, and picks nothing
        gmd.Click(x, y);
        gmd.WaitForStable();
        gmd.Send("Space");
        gmd.WaitFor("Colors: ◙ auto  □ dark  □ light  □ 16");
        gmd.Send("Space");
        gmd.WaitFor("Colors: □ auto  ◙ dark  □ light  □ 16");

        // Up leaves the row for the box above, which Space ticks, and Down, Down the one below, which
        // it unticks
        gmd.Send("Up");
        gmd.WaitForStable();
        gmd.Send("Space");
        gmd.WaitFor("◙ Show key hints at the bottom of the log");
        gmd.Send("Down");
        gmd.WaitForStable();
        gmd.Send("Down");
        gmd.WaitForStable();
        gmd.Send("Space");
        var screen = gmd.WaitFor("□ Color the code by its language");
        StringAssert.Contains(screen, "Colors: □ auto  ◙ dark  □ light  □ 16", "The arrows left Colors as it was");

        gmd.Send("Enter");
        gmd.WaitUntilGone("General:");
        StringAssert.Contains(File.ReadAllText(Path.Join(home.Path, ".gmdconfig")), "\"Colors\": \"dark\"");
    }

    // A click on an option of Colors picks that one
    [TestMethod]
    public async Task TestAClickOnAnOptionOfColorsPicksIt()
    {
        using var repo = await E2eRepo.CreateAsync();
        using var gmd = TmuxSession.StartGmd(repo);
        gmd.WaitFor("Initial");
        OpenConfig(gmd);

        var (x, y) = TmuxSession.PositionOf(gmd.WaitFor("Colors:"), "light");
        gmd.Click(x, y);

        gmd.WaitFor("Colors: □ auto  □ dark  ◙ light  □ 16");
    }

    // Sharing the branch structure pushes to origin, so turning it on says what is pushed first, and
    // Cancel, the default, leaves it off; Share turns it on; and turning it off says that what was
    // pushed stays on origin, and how it is removed
    [TestMethod]
    public async Task TestTurningSharingOnAndOffSaysWhatItMeans()
    {
        using var repo = await E2eRepo.CreateAsync();
        using var gmd = TmuxSession.StartGmd(repo);
        gmd.WaitFor("Initial");

        ToggleSharing(gmd, "◙ Share the branch structure");
        StringAssert.Contains(gmd.WaitFor("Share Branch Structure"), "refs/gmd-metadata-key-value/data");
        gmd.Send("Enter");
        gmd.WaitUntilGone("Share Branch Structure");
        Assert.IsFalse(IsSharing(repo), "Cancel is the default");

        ToggleSharing(gmd, "◙ Share the branch structure");
        gmd.WaitFor("Share Branch Structure");
        gmd.Send("M-s");
        gmd.WaitUntilGone("Share Branch Structure");
        Assert.IsTrue(IsSharing(repo));

        ToggleSharing(gmd, "□ Share the branch structure");
        StringAssert.Contains(
            gmd.WaitFor("What was pushed stays on origin"),
            "git push origin :refs/gmd-metadata-key-value/data"
        );
        gmd.Send("Enter");
        gmd.WaitUntilGone("What was pushed stays on origin");
        Assert.IsFalse(IsSharing(repo));
    }

    // Opens the Config dialog, clicks the box, and presses OK, the default button
    static void ToggleSharing(TmuxSession gmd, string toggled)
    {
        OpenConfig(gmd);
        var (x, y) = TmuxSession.PositionOf(gmd.WaitFor("Share the branch structure"), "Share the branch structure");
        gmd.Click(x, y);
        gmd.WaitFor(toggled);
        gmd.Send("Enter");
        gmd.WaitUntilGone("General:");
    }

    static bool IsSharing(TempRepo repo) =>
        File.ReadAllText(Path.Join(repo.Path, ".git", ".gmdconfig")).Contains("\"SyncMetaData\": true");

    static void OpenConfig(TmuxSession gmd)
    {
        gmd.Send("M");
        gmd.WaitFor("Repo Menu");
        gmd.SelectMenuItem("Config ...");
        gmd.Send("Enter");
        gmd.WaitFor("General:");
    }
}
