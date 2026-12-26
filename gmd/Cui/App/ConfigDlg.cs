using gmd.Common;
using gmd.Cui.Common;
using gmd.Cui.Common.Drawing;
using gmd.Installation;

namespace gmd.Cui.App;

// What a change of the config means for the repo shown: what it is read with changed, so it needs
// reading again, or showing new branches was turned on
record ConfigChange(bool IsReadAgain, bool IsShowNewBranchesTurnedOn);

interface IConfigDlg
{
    ConfigChange Show(string repoPath);
}

class ConfigDlg : IConfigDlg
{
    readonly Config config;
    readonly IRepoConfigService repoConfig;
    private readonly IUpdater updater;

    internal ConfigDlg(Config config, IRepoConfigService repoConfig, IUpdater updater)
    {
        this.config = config;
        this.repoConfig = repoConfig;
        this.updater = updater;
    }

    public ConfigChange Show(string repoPath)
    {
        int width = 60;
        int height = 27;

        var repoConf = repoConfig.Get(repoPath);
        var dlg = new UIDialog("Config", width, height);

        // Repo specific config
        dlg.AddLabel(1, 0, $"Repo '{repoPath}':");
        var isSyncMetaData = dlg.AddCheckBox(1, 1, ShareCheckBoxText, repoConf.SyncMetaData);
        var isShowNewBranches = dlg.AddCheckBox(1, 2, ShowNewBranchesText, repoConf.ShowNewBranches);
        dlg.AddLabel(1, 4, "Integration branches, besides develop and dev:");
        var integrationBranches = dlg.AddTextField(1, 6, width - 4, string.Join(", ", repoConf.IntegrationBranches));

        // General config
        dlg.AddLine(1, 8, width - 2);

        dlg.AddLabel(1, 9, $"General:");
        var isCheckUpdates = dlg.AddCheckBox(1, 10, "Check for new releases", config.CheckUpdates);
        var manager = updater.PackageManager;
        var isAutoUpdate = dlg.AddCheckBox(1, 11, AutoUpdateText(manager), config.AutoUpdate);
        var isAllowPreview = dlg.AddCheckBox(1, 12, AllowPreviewText(manager), config.AllowPreview);
        // A package manager updates gmd, with stable releases alone, so neither is gmd's to do then
        isAutoUpdate.Enabled = manager == null;
        isAllowPreview.Enabled = manager == null;
        var isSpellCheck = dlg.AddCheckBox(1, 13, "Spell check commit messages", config.SpellCheck);
        var isMergeDescriptions = dlg.AddCheckBox(1, 14, MergeDescriptionsText, config.ShowMergeDescriptions);
        var isShowKeyHints = dlg.AddCheckBox(1, 15, "Show key hints at the bottom of the log", config.ShowKeyHints);
        var isAddGmdToPath = dlg.AddCheckBox(1, 16, "Add gmd to PATH environment variable", IsGmdAddedToPathVariable());
        isAddGmdToPath.Visible = !Build.IsDevInstance() && Build.IsWindows;

        // The palette, see Palette.Choose: a row Space steps through, as it ticks the boxes around it
        var colors = dlg.AddChoice(1, 18, "Colors:", Palette.Settings, config.Colors);
        dlg.AddLabel(1, 19, Text.Dark("auto picks dark or light by the terminal's background,"));
        dlg.AddLabel(1, 20, Text.Dark("16 is the 16 colors of the terminal's theme"));
        var isColorCode = dlg.AddCheckBox(1, 22, "Color the code by its language", config.ColorCode);

        if (!dlg.ShowOkCancel())
            return new ConfigChange(false, false);

        // Sharing pushes to origin, so what it pushes is said before it is turned on, and that what was
        // pushed stays there when it is turned off
        var isSharing = isSyncMetaData.Checked;
        if (isSharing && !repoConf.SyncMetaData)
        {
            isSharing = UI.InfoMessage(ShareTitle, ShareText, 1, "Share", "Cancel") == 0;
        }
        else if (!isSharing && repoConf.SyncMetaData)
        {
            UI.InfoMessage(ShareTitle, StopSharingText);
        }

        // Update repo config
        var names = ParseNames(integrationBranches.Text);
        var isNamesChanged = !names.SequenceEqual(repoConf.IntegrationBranches);
        repoConfig.Set(repoPath, c =>
        {
            c.SyncMetaData = isSharing;
            c.ShowNewBranches = isShowNewBranches.Checked;
            c.IntegrationBranches = names;
        });

        // Update general config
        config.Set(c =>
        {
            c.CheckUpdates = isCheckUpdates.Checked;
            c.AutoUpdate = isAutoUpdate.Checked;
            c.AllowPreview = isAllowPreview.Checked;
            c.SpellCheck = isSpellCheck.Checked;
            c.ShowMergeDescriptions = isMergeDescriptions.Checked;
            c.ShowKeyHints = isShowKeyHints.Checked;
            c.Colors = colors.Option;
            c.ColorCode = isColorCode.Checked;
        });
        UI.UsePalette(colors.Option);

        UpdatePathVariable(isAddGmdToPath.Checked);
        updater.CheckUpdateAvailableAsync().RunInBackground();
        return new ConfigChange(isNamesChanged, isShowNewBranches.Checked && !repoConf.ShowNewBranches);
    }

    internal const string MergeDescriptionsText = "Show a merge's description in the log, not its subject";
    internal const string ShowNewBranchesText = "Show new branches automatically";
    internal const string ShareCheckBoxText = "Share the branch structure with others using gmd";
    const string ShareTitle = "Share Branch Structure";

    internal const string ShareText = """
        Gmd then pushes to origin which branch each commit is on, as you set it
        by hand and as your reflog says, for the commits origin has, and fetches
        what others who share it pushed, so that you see the same branches.

        That is commit ids and branch names alone, kept on origin in the ref
        refs/gmd-metadata-key-value/data, beside its branches and tags.
        """;

    internal const string StopSharingText = """
        What was pushed stays on origin, for the others who share it. This
        removes it, until one of them pushes it again:

        git push origin :refs/gmd-metadata-key-value/data
        """;

    // Saying why the box is greyed out when a package manager installed gmd
    internal static string AutoUpdateText(PackageManager? manager) =>
        manager == null ? "Auto update to new releases" : $"Auto update ({manager.Name} updates gmd)";

    internal static string AllowPreviewText(PackageManager? manager) =>
        manager == null ? "Allow preview releases" : $"Allow preview releases (not with {manager.Name})";

    // Branch names as typed, separated by commas or spaces
    internal static List<string> ParseNames(string text) =>
        text.Split([',', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries).Distinct().ToList();

    static void UpdatePathVariable(bool isAddGmdToPath)
    {
        if (Build.IsDevInstance() || !Build.IsWindows)
            return;

        if (isAddGmdToPath)
        {
            AddGmdToPathVariable();
        }
        else
        {
            RemoveGmdFromPathVariable();
        }
    }

    static bool IsGmdAddedToPathVariable()
    {
        string folderPath = Path.GetDirectoryName(Environment.ProcessPath)!.ToUpper();
        string pathsVariables = Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User) ?? "";
        var parts = pathsVariables.Split(';');

        return parts.FirstOrDefault(p => p.ToUpper() == folderPath) != null;
    }

    static void AddGmdToPathVariable()
    {
        if (IsGmdAddedToPathVariable())
            return;

        string folderPath = Path.GetDirectoryName(Environment.ProcessPath)!;
        string pathVariable = (Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User) ?? "").Trim();
        string newPathVariable = pathVariable != "" ? pathVariable + ";" + folderPath : folderPath;

        // Windows only, see UpdatePathVariable: the user PATH is a registry value there
        Environment.SetEnvironmentVariable("PATH", newPathVariable, EnvironmentVariableTarget.User);

        UI.InfoMessage(
            "Gmd",
            "Added gmd to PATH environment variable\n\n"
                + "You need to restart running terminals for the change to take effect"
        );
    }

    static void RemoveGmdFromPathVariable()
    {
        if (!IsGmdAddedToPathVariable())
            return;

        string folderPath = Path.GetDirectoryName(Environment.ProcessPath)!.ToUpper();

        string pathVariables = (
            Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User) ?? ""
        ).Trim();
        var parts = pathVariables.Split(';');
        string newPathVariable = String.Join(';', parts.Where(p => p.ToUpper() != folderPath));

        // Windows only, see UpdatePathVariable
        Environment.SetEnvironmentVariable("PATH", newPathVariable, EnvironmentVariableTarget.User);

        UI.InfoMessage(
            "Gmd",
            "Removed gmd from PATH environment variable\n\n"
                + "You need to restart running terminals for the change to take effect"
        );
    }
}
