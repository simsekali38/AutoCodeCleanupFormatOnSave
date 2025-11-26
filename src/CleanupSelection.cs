using System.Collections.Generic;
using System.IO;
using EnvDTE;
using EnvDTE80;
using Microsoft.VisualStudio.Shell;

namespace AutoCodeCleanupFormatOnSave
{
    internal static class CleanupSelection
    {
        public static List<string> GetSelectedFiles()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var dte = (DTE2)Package.GetGlobalService(typeof(DTE));
            var result = new List<string>();

            if (dte?.ToolWindows?.SolutionExplorer == null)
            {
                return result;
            }

            var selectedItems = (object[])dte.ToolWindows.SolutionExplorer.SelectedItems;
            if (selectedItems == null)
            {
                return result;
            }

            foreach (var si in selectedItems)
            {
                var hier = si as UIHierarchyItem;
                var projItem = hier?.Object as ProjectItem;
                if (projItem == null)
                {
                    continue;
                }

                try
                {
                    var path = projItem.FileNames[1];
                    if (!string.IsNullOrEmpty(path) && File.Exists(path))
                    {
                        result.Add(path);
                    }
                }
                catch
                {
                }
            }

            return result;
        }

        public static bool HasSupportedSelectedFiles()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var files = GetSelectedFiles();
            foreach (var f in files)
            {
                var ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext == ".cs" || ext == ".vb" || ext == ".fs")
                {
                    return true;
                }
            }

            return false;
        }

        public static bool IsSolutionSelected()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var dte = (DTE2)Package.GetGlobalService(typeof(DTE));
            if (dte?.ToolWindows?.SolutionExplorer == null)
            {
                return false;
            }

            var selectedItems = (object[])dte.ToolWindows.SolutionExplorer.SelectedItems;
            if (selectedItems == null || selectedItems.Length == 0)
            {
                return false;
            }

            foreach (var si in selectedItems)
            {
                if (si is UIHierarchyItem hierItem)
                {
                    if (hierItem.Object is Solution)
                    {
                        return true;
                    }

                    if (hierItem.Object is ProjectItem pi && pi.ContainingProject == null)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        public static bool IsProjectSelected()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var dte = (DTE2)Package.GetGlobalService(typeof(DTE));
            if (dte?.ToolWindows?.SolutionExplorer == null)
            {
                return false;
            }

            var selectedItems = (object[])dte.ToolWindows.SolutionExplorer.SelectedItems;
            if (selectedItems == null || selectedItems.Length == 0)
            {
                return false;
            }

            foreach (var si in selectedItems)
            {
                if (si is UIHierarchyItem hierItem && hierItem.Object is Project)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
