using System;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Text.Editor.Commanding;
using Microsoft.VisualStudio.Text.Editor.Commanding.Commands;

namespace AutoCodeCleanupFormatOnSave
{
    internal static class CleanupRunner
    {
        public static void RunForView(ITextView textView, ITextBuffer subjectBuffer)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var options = GeneralOptions.Instance;

            if (!options.Enabled && options.CommentMode == CommentRemovalMode.None)
            {
                return;
            }

            if (options.CommentMode != CommentRemovalMode.None &&
                subjectBuffer.Properties.TryGetProperty(typeof(ITextDocument), out ITextDocument doc) &&
                doc != null &&
                doc.FilePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            {
                CommentRemovalService.RemoveComments(subjectBuffer, options.CommentMode);
            }

            if (!options.Enabled)
            {
                return;
            }

            IEditorCommandHandlerService service =
                CleanupServices.EditorCommandFactory.GetService(textView);

            if (options.Profile == GeneralOptions.CodeCleanupProfile.Profile1)
            {
                var cmd = new CodeCleanUpDefaultProfileCommandArgs(textView, subjectBuffer);
                service.Execute((v, b) => cmd, null);
            }
            else if (options.Profile == GeneralOptions.CodeCleanupProfile.Profile2)
            {
                var cmd = new CodeCleanUpCustomProfileCommandArgs(textView, subjectBuffer);
                service.Execute((v, b) => cmd, null);
            }
        }
    }
}
