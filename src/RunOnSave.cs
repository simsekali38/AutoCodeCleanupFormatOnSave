using System;
using System.ComponentModel.Design;
using System.Threading;
using Microsoft;
using Microsoft.VisualStudio.Shell;
using Task = System.Threading.Tasks.Task;

namespace AutoCodeCleanupFormatOnSave
{
    internal sealed class RunOnSave
    {
        private static CancellationTokenSource _cts;

        public static async Task InitializeAsync(AsyncPackage package)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(package.DisposalToken);

            var commandService = await package.GetServiceAsync(typeof(IMenuCommandService)) as OleMenuCommandService;
            Assumes.Present(commandService);

            var runOnSaveId = new CommandID(
                PackageGuids.GuidAutoCodeCleanupFormatOnSavePackageCmdSet,
                PackageIds.RunOnSave);

            var runOnSaveItem = new OleMenuCommand(ExecuteRunOnSave, runOnSaveId);
            runOnSaveItem.BeforeQueryStatus += RunOnSave_BeforeQueryStatus;
            commandService.AddCommand(runOnSaveItem);

            var cleanupSolId = new CommandID(
                PackageGuids.GuidAutoCodeCleanupFormatOnSavePackageCmdSet,
                PackageIds.CleanupAndFormatSolution);

            var cleanupSolItem = new OleMenuCommand(OnCleanupSolutionClicked, cleanupSolId);
            cleanupSolItem.BeforeQueryStatus += CleanupSolution_BeforeQueryStatus;
            commandService.AddCommand(cleanupSolItem);

            var cleanupProjId = new CommandID(
                PackageGuids.GuidAutoCodeCleanupFormatOnSavePackageCmdSet,
                PackageIds.CleanupAndFormatProject);

            var cleanupProjItem = new OleMenuCommand(OnCleanupProjectClicked, cleanupProjId);
            cleanupProjItem.BeforeQueryStatus += CleanupProject_BeforeQueryStatus;
            commandService.AddCommand(cleanupProjItem);

            var cleanupFileId = new CommandID(
                PackageGuids.GuidAutoCodeCleanupFormatOnSavePackageCmdSet,
                PackageIds.CleanupAndFormatFile);

            var cleanupFileItem = new OleMenuCommand(OnCleanupFileClicked, cleanupFileId);
            cleanupFileItem.BeforeQueryStatus += CleanupFile_BeforeQueryStatus;
            commandService.AddCommand(cleanupFileItem);
        }

        private static void RunOnSave_BeforeQueryStatus(object sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var button = (OleMenuCommand)sender;
            button.Checked = GeneralOptions.Instance.Enabled;
        }

        private static void ExecuteRunOnSave(object sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var button = (OleMenuCommand)sender;

            GeneralOptions.Instance.Enabled = !button.Checked;
            GeneralOptions.Instance.Save();
        }

        private static void CleanupSolution_BeforeQueryStatus(object sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var button = (OleMenuCommand)sender;

            button.Visible = IsSolutionNodeSelected();
            button.Enabled = button.Visible;
        }

        private static void CleanupProject_BeforeQueryStatus(object sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var button = (OleMenuCommand)sender;

            button.Visible = IsProjectNodeSelected();
            button.Enabled = button.Visible;
        }

        private static void CleanupFile_BeforeQueryStatus(object sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var button = (OleMenuCommand)sender;

            button.Visible = CleanupSelection.HasSupportedSelectedFiles();
            button.Enabled = button.Visible;
        }

        private static void OnCleanupFileClicked(object sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (_cts != null)
            {
                _cts.Cancel();
                _cts.Dispose();
                _cts = null;
                return;
            }

            _cts = new System.Threading.CancellationTokenSource();
            var token = _cts.Token;

            var files = CleanupSelection.GetSelectedFiles();

#pragma warning disable VSSDK007
            ThreadHelper.JoinableTaskFactory.RunAsync(async () =>
            {
                try
                {
                    await CleanupEngine.RunForFilesAsync(files, token);
                }
                finally
                {
                    _cts?.Dispose();
                    _cts = null;
                }
            }).FileAndForget("AutoCodeCleanupFormatOnSave/CleanupFiles");
#pragma warning restore VSSDK007
        }

        private static bool IsSolutionNodeSelected()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            return CleanupSelection.IsSolutionSelected();
        }

        private static bool IsProjectNodeSelected()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            return CleanupSelection.IsProjectSelected();
        }

        private static void OnCleanupSolutionClicked(object sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            StartOrCancelCleanup(scopeSolution: true);
        }

        private static void OnCleanupProjectClicked(object sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            StartOrCancelCleanup(scopeSolution: false);
        }

        private static void StartOrCancelCleanup(bool scopeSolution)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (_cts != null)
            {
                _cts.Cancel();
                _cts.Dispose();
                _cts = null;
                return;
            }

            _cts = new CancellationTokenSource();
            var token = _cts.Token;

#pragma warning disable VSSDK007
            ThreadHelper.JoinableTaskFactory
                .RunAsync(async () =>
                {
                    try
                    {
                        await ExecuteCleanupAsync(scopeSolution, token);
                    }
                    finally
                    {
                        _cts?.Dispose();
                        _cts = null;
                    }
                })
                .FileAndForget(scopeSolution
                    ? "AutoCodeCleanupFormatOnSave/CleanupSolution"
                    : "AutoCodeCleanupFormatOnSave/CleanupProject");
#pragma warning restore VSSDK007
        }

        private static async Task ExecuteCleanupAsync(bool scopeSolution, CancellationToken token)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();

            if (scopeSolution)
            {
                await CleanupEngine.RunForSolutionAsync(token);
            }
            else
            {
                await CleanupEngine.RunForSelectedProjectsAsync(token);
            }
        }
    }
}
