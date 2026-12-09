using gmd.Cui.Common;
using gmd.Cui.Login;
using gmd.Cui.RepoView.Model;
using gmd.Server;

namespace gmd.Cui.RepoView.Commands;

// What every command class of the log view works with: the repo shown now, the view it is shown in,
// the server, the status line and the progress, how a command is run, and the other command classes.
//
// One, made with the log view, as the command classes are. They used to be made again with every
// snapshot of the repo, i.e. at every refresh, show or hide, and a command held the repo of when it
// was made: one that refreshed and went on had to fetch the view's new snapshot, and the command
// classes of that, to act on what it had just done. A command reads the repo when it runs instead,
// and Do hands it the snapshot as it starts, which it keeps until it ends.
class CommandContext
{
    public CommandContext(ICommandView view, IServer server, IProgress progress, IStatusLine status)
    {
        View = view;
        Server = server;
        Progress = progress;
        Status = status;
    }

    // The repo shown now, which every refresh replaces
    public IRepoSnapshot Snapshot => View.Snapshot;

    public ICommandView View { get; }
    public IServer Server { get; }
    public IProgress Progress { get; }
    public IStatusLine Status { get; }

    // The command classes, which call one another, so they are set here once all are made
    public IRepoCommands RepoCmds { get; set; } = null!;
    public ICommitCommands CommitCmds { get; set; } = null!;
    public IBranchCommands BranchCmds { get; set; } = null!;
    public IBranchCreateCommands CreateCmds { get; set; } = null!;
    public IBranchPushPullCommands PushPullCmds { get; set; } = null!;
    public IWorktreeCommands WorktreeCmds { get; set; } = null!;
    public IUndoCommands UndoCmds { get; set; } = null!;

    // Runs a command, as every command in the *Commands classes is run: in the background, with the
    // repo shown as it starts, the progress spinner shown while it runs and an error message box if it
    // fails. Three failures are not shown as errors: a Notice, a command that did not run for a reason
    // that is no failure, and a login the user cancelled go on the status line, and a command that
    // stopped on conflicts shows the repo as it now is, part way through the operation, and what to do
    // next (RepoCommands.ShowConflicts) rather than git's output.
    public void Do(Func<IRepoSnapshot, Task<Result>> action)
    {
        UI.RunInBackground(async () =>
        {
            using (Progress.Show())
            {
                var result = await action(Snapshot);
                if (result is Notice notice)
                {
                    Status.Notice(notice.Message);
                }
                else if (result is Error e && Git.ConflictError.IsIn(e))
                {
                    await View.RefreshAsync();
                    RepoCmds.ShowConflicts();
                }
                else if (
                    result is Error cancelled
                    && Git.LoginError.Find(cancelled) is { Failure: Git.LoginFailure.Cancelled }
                )
                {
                    Status.Notice("The login was cancelled");
                }
                else if (result is Error error)
                {
                    UI.ErrorMessage(LoginAdvice.Text(error));
                }
            }
        });
    }
}
