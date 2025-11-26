using EnvDTE;
using EnvDTE80;
using Microsoft.VisualStudio.Shell;

namespace AutoCodeCleanupFormatOnSave
{
    internal static class CleanupSelection
    {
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
