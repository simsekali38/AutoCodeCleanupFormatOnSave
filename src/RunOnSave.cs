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

            RegisterCommentModeCommands(commandService);
        }

        private static void RegisterCommentModeCommands(OleMenuCommandService commandService)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            AddCommentModeCommand(commandService, PackageIds.RemoveCommentsNone, CommentRemovalMode.None);
            AddCommentModeCommand(commandService, PackageIds.RemoveCommentsLine, CommentRemovalMode.Line);
            AddCommentModeCommand(commandService, PackageIds.RemoveCommentsBlock, CommentRemovalMode.Block);
            AddCommentModeCommand(commandService, PackageIds.RemoveCommentsXml, CommentRemovalMode.XmlDoc);
            AddCommentModeCommand(commandService, PackageIds.RemoveCommentsAll, CommentRemovalMode.All);

            AddCommentModeCommand(commandService, PackageIds.RemoveCommentsNoneSolution, CommentRemovalMode.None);
            AddCommentModeCommand(commandService, PackageIds.RemoveCommentsLineSolution, CommentRemovalMode.Line);
            AddCommentModeCommand(commandService, PackageIds.RemoveCommentsBlockSolution, CommentRemovalMode.Block);
            AddCommentModeCommand(commandService, PackageIds.RemoveCommentsXmlSolution, CommentRemovalMode.XmlDoc);
            AddCommentModeCommand(commandService, PackageIds.RemoveCommentsAllSolution, CommentRemovalMode.All);

            AddCommentModeCommand(commandService, PackageIds.RemoveCommentsNoneProject, CommentRemovalMode.None);
            AddCommentModeCommand(commandService, PackageIds.RemoveCommentsLineProject, CommentRemovalMode.Line);
            AddCommentModeCommand(commandService, PackageIds.RemoveCommentsBlockProject, CommentRemovalMode.Block);
            AddCommentModeCommand(commandService, PackageIds.RemoveCommentsXmlProject, CommentRemovalMode.XmlDoc);
            AddCommentModeCommand(commandService, PackageIds.RemoveCommentsAllProject, CommentRemovalMode.All);
        }

        private static void AddCommentModeCommand(
            OleMenuCommandService commandService,
            int commandId,
            CommentRemovalMode mode)
        {
            var id = new CommandID(PackageGuids.GuidAutoCodeCleanupFormatOnSavePackageCmdSet, commandId);

            var item = new OleMenuCommand((s, e) => SetCommentMode(mode), id);

            item.BeforeQueryStatus += (s, e) =>
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                var btn = (OleMenuCommand)s;

                btn.Checked = GeneralOptions.Instance.CommentMode == mode;

                btn.Visible =
                    CleanupSelection.HasSupportedSelectedFiles() ||
                    CleanupSelection.IsProjectSelected() ||
                    CleanupSelection.IsSolutionSelected();

                btn.Enabled = btn.Visible;
            };

            commandService.AddCommand(item);
        }

        private static void SetCommentMode(CommentRemovalMode mode)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            GeneralOptions.Instance.CommentMode = mode;
            GeneralOptions.Instance.Save();

            var bar = (Microsoft.VisualStudio.Shell.Interop.IVsStatusbar)ServiceProvider.GlobalProvider.GetService(typeof(Microsoft.VisualStudio.Shell.Interop.SVsStatusbar));

            if (bar != null)
            {
                bar.SetText("Comment mode: " + mode);
            }

            if (!GeneralOptions.Instance.Enabled)
            {
                return;
            }

            StartCleanupForCurrentSelection();
        }

        private static void StartCleanupForCurrentSelection()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (_cts != null)
            {
                return;
            }

            _cts = new CancellationTokenSource();
            var token = _cts.Token;

#pragma warning disable VSSDK007
            ThreadHelper.JoinableTaskFactory.RunAsync(async () =>
            {
                try
                {
                    if (CleanupSelection.IsSolutionSelected())
                    {
                        await CleanupEngine.RunForSolutionAsync(token);
                    }
                    else if (CleanupSelection.IsProjectSelected())
                    {
                        await CleanupEngine.RunForSelectedProjectsAsync(token);
                    }
                    else if (CleanupSelection.HasSupportedSelectedFiles())
                    {
                        var files = CleanupSelection.GetSelectedFiles();
                        await CleanupEngine.RunForFilesAsync(files, token);
                    }
                }
                finally
                {
                    _cts?.Dispose();
                    _cts = null;
                }
            }).FileAndForget("AutoCodeCleanupFormatOnSave/AutoCleanupAfterModeChange");
#pragma warning restore VSSDK007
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

            _cts = new CancellationTokenSource();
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
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(token);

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
