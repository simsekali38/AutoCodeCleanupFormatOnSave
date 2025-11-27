using System;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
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

            // C# dosyası mı?
            subjectBuffer.Properties.TryGetProperty(typeof(ITextDocument), out ITextDocument doc);
            bool isCSharpFile = doc != null &&
                doc.FilePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);

            if (isCSharpFile)
            {
                if (options.CommentMode != CommentRemovalMode.None)
                {
                    CommentRemovalService.RemoveComments(subjectBuffer, options.CommentMode);
                }

                if (options.ApplyStyleCopFixes)
                {
                    StyleCopFixService.ApplyFixes(subjectBuffer);
                }
            }

            if (!options.Enabled)
            {
                return;
            }

            if (textView == null || textView.IsClosed)
            {
                return;
            }

            // View gerçekten bu buffer'ı mı gösteriyor?
            if (textView.TextBuffer != subjectBuffer &&
                textView.TextDataModel?.DocumentBuffer != subjectBuffer)
            {
                return;
            }

            var factory = CleanupServices.EditorCommandFactory;
            if (factory == null)
            {
                return;
            }

            var handlerService =
                factory.GetService(textView) ??
                factory.GetService(textView, subjectBuffer);

            if (handlerService == null)
            {
                return;
            }

            if (options.Profile == GeneralOptions.CodeCleanupProfile.Profile1)
            {
                var cmd = new CodeCleanUpDefaultProfileCommandArgs(textView, subjectBuffer);
                handlerService.Execute((v, b) => cmd, null);
            }
            else
            {
                var cmd = new CodeCleanUpCustomProfileCommandArgs(textView, subjectBuffer);
                handlerService.Execute((v, b) => cmd, null);
            }
        }
    }
}
