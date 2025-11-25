using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.VisualStudio.Text;
using System;

namespace AutoCodeCleanupFormatOnSave
{
    internal static class CommentRemovalService
    {
        public static void RemoveComments(ITextBuffer buffer)
        {
            if (buffer is null)
            {
                throw new ArgumentNullException(nameof(buffer));
            }

            var snapshot = buffer.CurrentSnapshot;
            var text = snapshot.GetText();

            var updatedText = RemoveComments(text);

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

        private static string RemoveComments(string text)
        {
            var syntaxTree = CSharpSyntaxTree.ParseText(text);
            var root = syntaxTree.GetRoot();

            var rewriter = new CommentRemovalRewriter();
            var withoutComments = rewriter.Visit(root);

            return withoutComments.ToFullString();
        }

        private sealed class CommentRemovalRewriter : CSharpSyntaxRewriter
        {
            public override SyntaxTrivia VisitTrivia(SyntaxTrivia trivia)
            {
                if (IsCommentTrivia(trivia))
                {
                    return default;
                }

                return base.VisitTrivia(trivia);
            }

            private static bool IsCommentTrivia(SyntaxTrivia trivia)
            {
                switch (trivia.Kind())
                {
                    case SyntaxKind.SingleLineCommentTrivia:
                    case SyntaxKind.MultiLineCommentTrivia:
                    case SyntaxKind.SingleLineDocumentationCommentTrivia:
                    case SyntaxKind.MultiLineDocumentationCommentTrivia:
                    case SyntaxKind.DocumentationCommentExteriorTrivia:
                        return true;
                    default:
                        return false;
                }
            }
        }
    }
}
