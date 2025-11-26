using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EnvDTE;
using EnvDTE80;
using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.Editor;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.TextManager.Interop;

namespace AutoCodeCleanupFormatOnSave
{
    internal static class CleanupEngine
    {
        private static Guid _outputPaneGuid = new Guid("F11D0A50-8C1E-4A4C-9E5E-AD6A0E9E3A11");

        public static async Task RunForSolutionAsync(CancellationToken token)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(token);

            var dte = (DTE2)Package.GetGlobalService(typeof(DTE));
            var projects = GetAllProjects(dte.Solution);

            await RunForProjectsAsync(projects, token);
        }

        public static async Task RunForSelectedProjectsAsync(CancellationToken token)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(token);

            var dte = (DTE2)Package.GetGlobalService(typeof(DTE));
            var selected = (object[])dte.ToolWindows.SolutionExplorer.SelectedItems;

            var projects = new List<Project>();
            foreach (var si in selected)
            {
                if (si is UIHierarchyItem hier && hier.Object is Project p)
                {
                    projects.Add(p);
                }
            }

            await RunForProjectsAsync(projects, token);
        }

        public static async Task RunForFilesAsync(IEnumerable<string> files, CancellationToken token)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(token);

            var targetFiles = files
                .Where(IsSupportedFile)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            await CleanupFilesAsync(targetFiles, token);
        }

        private static async Task RunForProjectsAsync(IEnumerable<Project> projects, CancellationToken token)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(token);

            var files = new List<string>();

            foreach (var project in projects)
            {
                token.ThrowIfCancellationRequested();
                CollectFiles(project.ProjectItems, files);
            }

            var targetFiles = files
                .Where(IsSupportedFile)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            await CleanupFilesAsync(targetFiles, token);
        }

        private static bool IsSupportedFile(string path)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            return ext == ".cs" || ext == ".vb" || ext == ".fs";
        }

        private static void CollectFiles(ProjectItems items, List<string> acc)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (items == null)
            {
                return;
            }

            foreach (ProjectItem item in items)
            {
                try
                {
                    var file = item.FileNames[1];
                    if (!string.IsNullOrEmpty(file) && File.Exists(file))
                    {
                        acc.Add(file);
                    }
                }
                catch
                {
                }

                if (item.ProjectItems != null && item.ProjectItems.Count > 0)
                {
                    CollectFiles(item.ProjectItems, acc);
                }
            }
        }

        private static List<Project> GetAllProjects(Solution solution)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var list = new List<Project>();
            foreach (Project p in solution.Projects)
            {
                FlattenProject(p, list);
            }

            return list;
        }

        private static void FlattenProject(Project project, List<Project> acc)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (project == null)
            {
                return;
            }

            if (project.Kind == ProjectKinds.vsProjectKindSolutionFolder)
            {
                foreach (ProjectItem item in project.ProjectItems)
                {
                    FlattenProject(item.SubProject, acc);
                }

                return;
            }

            acc.Add(project);
        }

        private static async Task CleanupFilesAsync(List<string> files, CancellationToken token)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(token);

            var dte = (DTE2)Package.GetGlobalService(typeof(EnvDTE.DTE));
            var initiallyOpen = GetInitiallyOpenDocuments(dte);

            var bar = GetStatusBar();
            var pane = GetOrCreateOutputPane();
            pane?.Clear();

            int total = files.Count;
            int processed = 0;
            int errors = 0;

            var sw = System.Diagnostics.Stopwatch.StartNew();

            Log(pane, $"=== Cleanup started at {DateTime.Now:HH:mm:ss} | Total files: {total} ===");

            bool fastMode = GeneralOptions.Instance.FastMode;

            try
            {
                for (int i = 0; i < total; i++)
                {
                    token.ThrowIfCancellationRequested();

                    var file = files[i];

                    UpdateStatus(bar, i + 1, total, file, sw.Elapsed);
                    Log(pane, $"[{i + 1}/{total}] {file}");

                    try
                    {
                        if (fastMode)
                        {
                            if (InvisibleCleanupRunner.TryOpenInvisible(file, out var buffer, out var inv))
                            {
                                try
                                {
                                    InvisibleCleanupRunner.RunCleanupOnBuffer(buffer);

                                    VsShellUtilities.OpenDocument(ServiceProvider.GlobalProvider, file);
                                    dte.ActiveDocument?.Save();
                                }
                                finally
                                {
                                    InvisibleCleanupRunner.CloseInvisible(inv);
                                    CloseIfWeOpenedIt(dte, file, initiallyOpen);
                                }
                            }
                            else
                            {
                                Log(pane, $"   SKIP (cannot open invisible): {file}");
                            }
                        }
                        else
                        {
                            VsShellUtilities.OpenDocument(ServiceProvider.GlobalProvider, file);

                            if (!TryGetActiveTextView(out var view, out var buffer))
                            {
                                Log(pane, $"   SKIP (no active view): {file}");
                                CloseIfWeOpenedIt(dte, file, initiallyOpen);
                                continue;
                            }

                            CleanupRunner.RunForView(view, buffer);
                            dte.ActiveDocument?.Save();

                            CloseIfWeOpenedIt(dte, file, initiallyOpen);
                        }

                        processed++;
                    }
                    catch (Exception ex)
                    {
                        errors++;
                        Log(pane, $"   ERROR: {ex.Message}");
                        System.Diagnostics.Debug.WriteLine(ex);
                        CloseIfWeOpenedIt(dte, file, initiallyOpen);
                    }
                }

                sw.Stop();

                var summary =
                    $"Finished. Processed: {processed}/{total}, Errors: {errors}, Time: {sw.Elapsed:mm\\:ss}";

                bar?.SetText(summary);
                Log(pane, summary);
            }
            catch (OperationCanceledException)
            {
                sw.Stop();

                var msg =
                    $"Cancelled. Processed: {processed}/{total}, Errors: {errors}, Time: {sw.Elapsed:mm\\:ss}";

                bar?.SetText(msg);
                Log(pane, msg);
            }
            finally
            {
                ClearStatus(bar);
                Log(pane, $"=== Cleanup ended at {DateTime.Now:HH:mm:ss} ===");
            }
        }

        private static bool TryGetActiveTextView(out ITextView view, out Microsoft.VisualStudio.Text.ITextBuffer buffer)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            view = null;
            buffer = null;

            var txtMgr = (IVsTextManager)ServiceProvider.GlobalProvider.GetService(typeof(SVsTextManager));
            if (txtMgr == null)
            {
                return false;
            }

            txtMgr.GetActiveView(1, null, out var vsView);
            if (vsView == null)
            {
                return false;
            }

            var componentModel = (IComponentModel)ServiceProvider.GlobalProvider.GetService(typeof(SComponentModel));
            if (componentModel == null)
            {
                return false;
            }

            var adapterFactory = componentModel.GetService<IVsEditorAdaptersFactoryService>();
            if (adapterFactory == null)
            {
                return false;
            }

            view = adapterFactory.GetWpfTextView(vsView);
            buffer = view?.TextBuffer;

            return view != null && buffer != null;
        }

        private static HashSet<string> GetInitiallyOpenDocuments(DTE2 dte)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (Document doc in dte.Documents)
            {
                try
                {
                    if (!string.IsNullOrEmpty(doc.FullName))
                    {
                        set.Add(doc.FullName);
                    }
                }
                catch
                {
                }
            }

            return set;
        }

        private static void CloseIfWeOpenedIt(DTE2 dte, string filePath, HashSet<string> initiallyOpen)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (initiallyOpen.Contains(filePath))
            {
                return;
            }

            var active = dte.ActiveDocument;
            if (active != null && string.Equals(active.FullName, filePath, StringComparison.OrdinalIgnoreCase))
            {
                active.Close(vsSaveChanges.vsSaveChangesYes);
            }
        }

        private static IVsStatusbar GetStatusBar()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            return (IVsStatusbar)ServiceProvider.GlobalProvider.GetService(typeof(SVsStatusbar));
        }

        private static void UpdateStatus(IVsStatusbar bar, int current, int total, string file, TimeSpan elapsed)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            double avgSec = current > 0 ? elapsed.TotalSeconds / current : 0;
            double remainingSec = avgSec * (total - current);
            var eta = TimeSpan.FromSeconds(remainingSec);

            string text =
                $"Cleanup and Format {current}/{total}: {Path.GetFileName(file)} " +
                $"| Elapsed: {elapsed:mm\\:ss} | ETA: {eta:mm\\:ss}";

            bar?.SetText(text);

            uint labelId = 1;
            bar?.Progress(ref labelId, 1, "Cleanup and Format", (uint)current, (uint)total);
        }

        private static void ClearStatus(IVsStatusbar bar)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            uint labelId = 1;
            bar?.Progress(ref labelId, 0, string.Empty, 0, 0);
            bar?.SetText("Cleanup and Format finished");
        }

        private static IVsOutputWindowPane GetOrCreateOutputPane()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var output = ServiceProvider.GlobalProvider.GetService(typeof(SVsOutputWindow)) as IVsOutputWindow;
            if (output == null)
            {
                return null;
            }

            output.CreatePane(ref _outputPaneGuid, "Cleanup and Format", fInitVisible: 1, fClearWithSolution: 0);

            output.GetPane(ref _outputPaneGuid, out var pane);
            return pane;
        }

        private static void Log(IVsOutputWindowPane pane, string message)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            pane?.OutputStringThreadSafe(message + Environment.NewLine);
        }
    }
}
