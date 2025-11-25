using EnvDTE;
using EnvDTE80;
using Microsoft.VisualStudio.Commanding;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Text.Editor.Commanding;
using Microsoft.VisualStudio.Text.Editor.Commanding.Commands;
using Microsoft.VisualStudio.Utilities;
using System;
using System.ComponentModel.Composition;

namespace AutoCodeCleanupFormatOnSave
{
    [Export(typeof(ICommandHandler))]
    [Name(nameof(SaveHandler))]
    [ContentType("csharp")]
    [ContentType("basic")]
    [ContentType("f#")]
    [TextViewRole(PredefinedTextViewRoles.PrimaryDocument)]
    public class SaveHandler : ICommandHandler<SaveCommandArgs>
    {
        public string DisplayName => nameof(SaveHandler);

        private readonly IEditorCommandHandlerServiceFactory _commandService;

        [ImportingConstructor]
        public SaveHandler(IEditorCommandHandlerServiceFactory commandService)
        {
            _commandService = commandService;
        }

        public bool ExecuteCommand(SaveCommandArgs args, CommandExecutionContext executionContext)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            args.SubjectBuffer.Properties.TryGetProperty(typeof(ITextDocument), out ITextDocument textDoc);

            if (textDoc != null)
            {
                var filePath = textDoc.FilePath;

                var dte = Package.GetGlobalService(typeof(DTE)) as DTE2;
                ProjectItem item = dte.Solution?.FindProjectItem(filePath);

                if (string.IsNullOrEmpty(item?.ContainingProject?.FullName))
                {
                    return true;
                }
            }

            var options = GeneralOptions.Instance;

            if (!options.Enabled && !options.RemoveComments)
            {
                return true;
            }

            try
            {
                if (options.Enabled)
                {
                    IEditorCommandHandlerService service = _commandService.GetService(args.TextView);

                    if (options.Profile == GeneralOptions.CodeCleanupProfile.Profile1)
                    {
                        var cmd = new CodeCleanUpDefaultProfileCommandArgs(args.TextView, args.SubjectBuffer);
                        service.Execute((v, b) => cmd, null);
                    }

                    else if (options.Profile == GeneralOptions.CodeCleanupProfile.Profile2)
                    {
                        var cmd = new CodeCleanUpCustomProfileCommandArgs(args.TextView, args.SubjectBuffer);
                        service.Execute((v, b) => cmd, null);
                    }
                }

                if (options.RemoveComments && IsCSharpDocument(textDoc))
                {
                    CommentRemovalService.RemoveComments(args.SubjectBuffer);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex);
            }

            return true;
        }

        public CommandState GetCommandState(SaveCommandArgs args)
        {
            return CommandState.Available;
        }

        private static bool IsCSharpDocument(ITextDocument textDocument)
        {
            if (textDocument is null)
            {
                return false;
            }

            var filePath = textDocument.FilePath;

            return !string.IsNullOrEmpty(filePath) &&
                   filePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
        }
    }
}
