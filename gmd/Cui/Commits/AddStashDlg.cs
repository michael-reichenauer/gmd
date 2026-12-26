using gmd.Cui.Common;

// Making and reading a commit: the commit dialog, which amends too, the squash and stash dialogs,
// and the details pane below the log and the blame, with the message and the changed files of the
// cursor's commit (CommitDetailsView). Which files a commit takes (CommitFiles), the message as
// subject and body (CommitMessage) and the pane's rows (CommitDetailsRows) are plain classes with
// no view, tested without a terminal.
namespace gmd.Cui.Commits;

interface IAddStashDlg
{
    Result<string> Show();
}

class AddStashDlg : IAddStashDlg
{
    public Result<string> Show()
    {
        var dlg = new UIDialog("Stash", 44, 7);
        dlg.AddLabel(1, 0, "Stash Message:");
        var name = dlg.AddTextField(1, 1, 40, "");

        if (!dlg.ShowOkCancel(name))
            return new Error();

        return name.Text.Trim();
    }
}
