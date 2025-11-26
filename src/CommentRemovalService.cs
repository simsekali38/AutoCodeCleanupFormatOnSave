using System;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.VisualStudio.Text;

namespace AutoCodeCleanupFormatOnSave
{
    internal static class CommentRemovalService
    {
        public static void RemoveComments(ITextBuffer buffer)
        {
            RemoveComments(buffer, CommentRemovalMode.All);
        }

        public static void RemoveComments(ITextBuffer buffer, CommentRemovalMode mode)
        {
            if (buffer == null)
            {
                throw new ArgumentNullException(nameof(buffer));
            }

            if (mode == CommentRemovalMode.None)
            {
                return;
            }

            var snapshot = buffer.CurrentSnapshot;
            var text = snapshot.GetText();

            var updatedText = RemoveComments(text, mode);

            if (string.Equals(text, updatedText, StringComparison.Ordinal))
            {
                return;
            }

            using (var edit = buffer.CreateEdit())
            {
                edit.Replace(0, snapshot.Length, updatedText);
                edit.Apply();
            }
        }

        private static string RemoveComments(string text, CommentRemovalMode mode)
        {
            var syntaxTree = CSharpSyntaxTree.ParseText(text);
            var root = syntaxTree.GetRoot();

            var rewriter = new CommentRemovalRewriter(mode);
            var withoutComments = rewriter.Visit(root);

            return withoutComments.ToFullString();
        }

        private sealed class CommentRemovalRewriter : CSharpSyntaxRewriter
        {
            private readonly CommentRemovalMode _mode;

            public CommentRemovalRewriter(CommentRemovalMode mode)
            {
                _mode = mode;
            }

            public override SyntaxTrivia VisitTrivia(SyntaxTrivia trivia)
            {
                if (ShouldRemove(trivia, _mode))
                {
                    return default(SyntaxTrivia);
                }

                return base.VisitTrivia(trivia);
            }

            private static bool ShouldRemove(SyntaxTrivia trivia, CommentRemovalMode mode)
            {
                var kind = trivia.Kind();

                if (mode == CommentRemovalMode.Line)
                {
                    return kind == SyntaxKind.SingleLineCommentTrivia;
                }

                if (mode == CommentRemovalMode.Block)
                {
                    return kind == SyntaxKind.MultiLineCommentTrivia;
                }

                if (mode == CommentRemovalMode.XmlDoc)
                {
                    return kind == SyntaxKind.SingleLineDocumentationCommentTrivia
                        || kind == SyntaxKind.MultiLineDocumentationCommentTrivia
                        || kind == SyntaxKind.DocumentationCommentExteriorTrivia;
                }

                if (mode == CommentRemovalMode.All)
                {
                    return kind == SyntaxKind.SingleLineCommentTrivia
                        || kind == SyntaxKind.MultiLineCommentTrivia
                        || kind == SyntaxKind.SingleLineDocumentationCommentTrivia
                        || kind == SyntaxKind.MultiLineDocumentationCommentTrivia
                        || kind == SyntaxKind.DocumentationCommentExteriorTrivia;
                }

                return false;
            }
        }
    }
}
