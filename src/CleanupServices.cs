using System;
using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Text.Editor.Commanding;

namespace AutoCodeCleanupFormatOnSave
{
    internal static class CleanupServices
    {
        public static IEditorCommandHandlerServiceFactory EditorCommandFactory { get; private set; }

        public static void Initialize(IServiceProvider sp)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var componentModel = (IComponentModel)sp.GetService(typeof(SComponentModel));
            if (componentModel == null)
            {
                return;
            }

            EditorCommandFactory = componentModel.GetService<IEditorCommandHandlerServiceFactory>();
        }
    }
}
