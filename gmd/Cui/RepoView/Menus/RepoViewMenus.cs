using gmd.Common;
using gmd.Cui.App;
using gmd.Cui.Common;
using gmd.Cui.RepoView.Commands;
using gmd.Cui.RepoView.Model;

namespace gmd.Cui.RepoView.Menus;

interface IRepoViewMenus
{
    void ShowRepoMenu(int x, int y);
    void ShowCommitMenu(int x, int y, int index);
    void ShowBranchMenu(int x, int y, string branchName);
    void ShowCommitBranchesMenu(int x, int y);
    void ShowOpenBranchMenu(int x = Menu.Center, int y = 0);
    void ShowStashMenu(int x = Menu.Center, int y = 0);
    void ShowCopyMenu(int x, int y);
    void ShowMergeFromMenu(int x = Menu.Center, int y = 0);
    void ShowMergeToMenu(int x = Menu.Center, int y = 0);
    void ShowOpenRepoMenu(int x = Menu.Center, int y = 0);
    void ShowDiffBranchToMenu(int x, int y, string branchName);
    void ShowPushMenu(int x, int y);
    void ShowPullMenu(int x, int y);
    void ShowOperationMenu(int x, int y);
    void ShowHiddenNewsMenu(int x, int y);
}

class RepoViewMenus : IRepoViewMenus
{
    readonly IRepoMenu repoMenu;
    readonly ICommitMenu commitMenu;
    readonly IBranchMenu branchMenu;

    // Made with each snapshot of the repo, which a menu shows as it was when it was shown, with the
    // command classes, which act on the repo as it is when they run
    internal RepoViewMenus(
        IRepoSnapshot repo,
        CommandContext commands,
        Config config,
        IConfigDlg configDlg,
        DiffMark diffMark
    )
    {
        // Each menu has items of the other's, so the repo menu's Show Branch is had through a callback:
        // branchMenu is made on the next line, and the callback is called only as the menu is shown
        repoMenu = new RepoMenu(repo, commands, config, configDlg, () => branchMenu!.GetShowBranchSubMenu());
        branchMenu = new BranchMenu(repoMenu, repo, commands);
        commitMenu = new CommitMenu(repoMenu, branchMenu, repo, commands, diffMark);
    }

    public void ShowRepoMenu(int x, int y) => repoMenu.Show(x, y);

    public void ShowCommitMenu(int x, int y, int index) => commitMenu.Show(x, y, index);

    public void ShowBranchMenu(int x, int y, string branchName) => branchMenu.Show(x, y, branchName);

    public void ShowCommitBranchesMenu(int x, int y) => branchMenu.ShowCommitBranchesMenu(x, y);

    public void ShowMergeFromMenu(int x = Menu.Center, int y = 0) => branchMenu.ShowMergeFromMenu(x, y);

    public void ShowMergeToMenu(int x = Menu.Center, int y = 0) => branchMenu.ShowMergeToMenu(x, y);

    public void ShowOpenRepoMenu(int x = Menu.Center, int y = 0) => repoMenu.ShowOpenRepo(x, y);

    public void ShowOpenBranchMenu(int x = Menu.Center, int y = 0) => branchMenu.ShowOpenBranchMenu(x, y);

    public void ShowStashMenu(int x = Menu.Center, int y = 0) => commitMenu.ShowStashMenu(x, y);

    public void ShowCopyMenu(int x, int y) => commitMenu.ShowCopyMenu(x, y);

    public void ShowDiffBranchToMenu(int x, int y, string branchName) =>
        branchMenu.ShowDiffBranchToMenu(x, y, branchName);

    public void ShowPushMenu(int x, int y) => branchMenu.ShowPushMenu(x, y);

    public void ShowPullMenu(int x, int y) => branchMenu.ShowPullMenu(x, y);

    public void ShowHiddenNewsMenu(int x, int y) => branchMenu.ShowHiddenNewsMenu(x, y);

    public void ShowOperationMenu(int x, int y) => repoMenu.ShowOperationMenu(x, y);
}
