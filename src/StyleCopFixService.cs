using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Host.Mef;
using Microsoft.CodeAnalysis.Text;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Text;

namespace AutoCodeCleanupFormatOnSave
{
    internal static class StyleCopFixService
    {
        private const int _maxDiagnosticsPerRun = 200;

        private static readonly object Gate = new object();

        private static readonly TimeSpan RunTimeout = TimeSpan.FromSeconds(3);

        private static IReadOnlyList<DiagnosticAnalyzer> cachedAnalyzers;
        private static IReadOnlyList<CodeFixProvider> cachedFixProviders;
        private static Dictionary<string, List<CodeFixProvider>> cachedFixMap;

        private static int isRunning;

        public static bool ApplyFixes(ITextBuffer buffer)
        {
            if (buffer == null)
            {
                throw new ArgumentNullException(nameof(buffer));
            }

            if (Interlocked.Exchange(ref isRunning, 1) == 1)
            {
                return false;
            }

            try
            {
                ITextDocument textDoc;
                if (!buffer.Properties.TryGetProperty(typeof(ITextDocument), out textDoc) ||
                    textDoc == null ||
                    string.IsNullOrEmpty(textDoc.FilePath) ||
                    !textDoc.FilePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                ITextSnapshot snapshot = buffer.CurrentSnapshot;
                string text = snapshot.GetText();

                if (string.IsNullOrWhiteSpace(text))
                {
                    return false;
                }

                EnsureCaches();

                if (cachedAnalyzers == null || cachedAnalyzers.Count == 0)
                {
                    return EnsureTrailingNewline(buffer, snapshot, text);
                }

                string fixedText;

                using (var cts = new CancellationTokenSource(RunTimeout))
                {
                    try
                    {
                        fixedText = ThreadHelper.JoinableTaskFactory.Run(async () =>
                            await FixTextAsync(textDoc.FilePath, text, cts.Token).ConfigureAwait(false));
                    }
                    catch (OperationCanceledException)
                    {
                        return false;
                    }
                }

                if (fixedText == null)
                {
                    return false;
                }

                fixedText = PostProcessFixedText(fixedText, textDoc.FilePath);

                if (!fixedText.EndsWith(Environment.NewLine, StringComparison.Ordinal))
                {
                    fixedText += Environment.NewLine;
                }

                if (string.Equals(text, fixedText, StringComparison.Ordinal))
                {
                    return false;
                }

                using (ITextEdit edit = buffer.CreateEdit())
                {
                    edit.Replace(0, snapshot.Length, fixedText);
                    edit.Apply();
                }

                return true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("StyleCop fix error: " + ex);
                return false;
            }
            finally
            {
                Interlocked.Exchange(ref isRunning, 0);
            }
        }

        private static async Task<string> FixTextAsync(string filePath, string text, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();

            MefHostServices host = MefHostServices.Create(MefHostServices.DefaultAssemblies);

            using (var workspace = new AdhocWorkspace(host))
            {
                ProjectInfo projectInfo = ProjectInfo.Create(
                    ProjectId.CreateNewId(),
                    VersionStamp.Create(),
                    "TempStyleCopProject",
                    "TempStyleCopProject",
                    LanguageNames.CSharp,
                    compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary),
                    parseOptions: new CSharpParseOptions(LanguageVersion.Latest));

                workspace.AddProject(projectInfo);

                Project project = workspace.CurrentSolution.GetProject(projectInfo.Id);
                project = project.AddMetadataReferences(GetDefaultMetadataReferences());
                project = project.AddAnalyzerReferences(GetAnalyzerReferencesFromLoadedAssemblies());

                DocumentId docId = DocumentId.CreateNewId(project.Id);
                DocumentInfo docInfo = DocumentInfo.Create(
                    docId,
                    Path.GetFileName(filePath),
                    loader: TextLoader.From(TextAndVersion.Create(SourceText.From(text), VersionStamp.Create())),
                    filePath: filePath);

                workspace.AddDocument(docInfo);

                Document document = workspace.CurrentSolution.GetDocument(docId);

                List<Diagnostic> diagnostics = await GetStyleCopDiagnosticsAsync(document, token).ConfigureAwait(false);
                if (diagnostics.Count == 0)
                {
                    return null;
                }

                List<Diagnostic> enabledDiagnostics = diagnostics
                    .Where(d => d.Id.StartsWith("SA", StringComparison.OrdinalIgnoreCase))
                    .Where(d => !IsXmlDocRelated(d.Id))
                    .Where(d => IsEnabledByEditorConfig(document, d))
                    .OrderBy(d => Bucket(d.Id))
                    .ThenByDescending(d => d.Severity)
                    .ThenBy(d => d.Location.SourceSpan.Start)
                    .Take(_maxDiagnosticsPerRun)
                    .ToList();

                if (enabledDiagnostics.Count == 0 ||
                    cachedFixMap == null ||
                    cachedFixMap.Count == 0)
                {
                    return null;
                }

                Document currentDoc = document;

                for (int i = 0; i < enabledDiagnostics.Count; i++)
                {
                    token.ThrowIfCancellationRequested();

                    Diagnostic diag = enabledDiagnostics[i];

                    List<CodeFixProvider> providersForDiag;
                    if (!cachedFixMap.TryGetValue(diag.Id, out providersForDiag))
                    {
                        continue;
                    }

                    for (int p = 0; p < providersForDiag.Count; p++)
                    {
                        token.ThrowIfCancellationRequested();

                        CodeFixProvider provider = providersForDiag[p];
                        IReadOnlyList<CodeAction> actions =
                            await GetFixActionsAsync(currentDoc, provider, diag, token).ConfigureAwait(false);

                        if (actions.Count == 0)
                        {
                            continue;
                        }

                        currentDoc =
                            await ApplyCodeActionAsync(currentDoc, actions[0], token).ConfigureAwait(false);
                        break;
                    }
                }

                SourceText newText = await currentDoc.GetTextAsync(token).ConfigureAwait(false);
                return newText.ToString();
            }
        }

        private static void EnsureCaches()
        {
            LoadStyleCopAssembliesFromExtensionFolder();

            if (cachedAnalyzers != null &&
                cachedFixProviders != null &&
                cachedFixMap != null)
            {
                return;
            }

            lock (Gate)
            {
                if (cachedAnalyzers != null &&
                    cachedFixProviders != null &&
                    cachedFixMap != null)
                {
                    return;
                }

                cachedAnalyzers = LoadStyleCopAnalyzers();
                cachedFixProviders = LoadStyleCopFixProviders();
                cachedFixMap = BuildFixMap(cachedFixProviders);
            }
        }

        private static void LoadStyleCopAssembliesFromExtensionFolder()
        {
            try
            {
                string baseDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                if (string.IsNullOrEmpty(baseDir))
                {
                    return;
                }

                string scAnalyzerPath = Path.Combine(baseDir, "StyleCop.Analyzers.dll");
                if (File.Exists(scAnalyzerPath))
                {
                    Assembly.LoadFrom(scAnalyzerPath);
                }

                string scFixPath = Path.Combine(baseDir, "StyleCop.Analyzers.CodeFixes.dll");
                if (File.Exists(scFixPath))
                {
                    Assembly.LoadFrom(scFixPath);
                }
            }
            catch
            {
            }
        }

        private static IEnumerable<MetadataReference> GetDefaultMetadataReferences()
        {
            var refs = new List<MetadataReference>();

            void Add(Type t)
            {
                string loc = t.Assembly.Location;
                if (!string.IsNullOrEmpty(loc) && File.Exists(loc))
                {
                    refs.Add(MetadataReference.CreateFromFile(loc));
                }
            }

            Add(typeof(object));
            Add(typeof(Enumerable));
            Add(typeof(Uri));
            Add(typeof(System.Runtime.GCSettings));
            Add(typeof(System.Xml.XmlDocument));
            Add(typeof(Microsoft.CSharp.RuntimeBinder.Binder));

            return refs.Distinct();
        }

        private static IReadOnlyList<DiagnosticAnalyzer> LoadStyleCopAnalyzers()
        {
            var analyzers = new List<DiagnosticAnalyzer>();

            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                string name = asm.GetName().Name ?? string.Empty;
                if (name.IndexOf("StyleCop", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                Type[] types;
                try
                {
                    types = asm.GetTypes();
                }
                catch (ReflectionTypeLoadException rtle)
                {
                    types = rtle.Types.Where(t => t != null).ToArray();
                }

                foreach (Type t in types)
                {
                    if (t == null || t.IsAbstract)
                    {
                        continue;
                    }

                    if (!typeof(DiagnosticAnalyzer).IsAssignableFrom(t))
                    {
                        continue;
                    }

                    try
                    {
                        analyzers.Add((DiagnosticAnalyzer)Activator.CreateInstance(t));
                    }
                    catch
                    {
                    }
                }
            }

            return analyzers;
        }

        private static IReadOnlyList<CodeFixProvider> LoadStyleCopFixProviders()
        {
            var providers = new List<CodeFixProvider>();

            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                string name = asm.GetName().Name ?? string.Empty;
                if (name.IndexOf("StyleCop", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                Type[] types;
                try
                {
                    types = asm.GetTypes();
                }
                catch (ReflectionTypeLoadException rtle)
                {
                    types = rtle.Types.Where(t => t != null).ToArray();
                }

                foreach (Type t in types)
                {
                    if (t == null || t.IsAbstract)
                    {
                        continue;
                    }

                    if (!typeof(CodeFixProvider).IsAssignableFrom(t))
                    {
                        continue;
                    }

                    try
                    {
                        providers.Add((CodeFixProvider)Activator.CreateInstance(t));
                    }
                    catch
                    {
                    }
                }
            }

            return providers;
        }

        private static Dictionary<string, List<CodeFixProvider>> BuildFixMap(IEnumerable<CodeFixProvider> providers)
        {
            var map = new Dictionary<string, List<CodeFixProvider>>(StringComparer.OrdinalIgnoreCase);

            foreach (CodeFixProvider p in providers)
            {
                foreach (string id in p.FixableDiagnosticIds)
                {
                    List<CodeFixProvider> list;
                    if (!map.TryGetValue(id, out list))
                    {
                        list = new List<CodeFixProvider>();
                        map[id] = list;
                    }

                    list.Add(p);
                }
            }

            return map;
        }

        private static IEnumerable<AnalyzerReference> GetAnalyzerReferencesFromLoadedAssemblies()
        {
            var refs = new List<AnalyzerReference>();

            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                string name = asm.GetName().Name ?? string.Empty;
                if (name.IndexOf("StyleCop", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                string loc = asm.Location;
                if (string.IsNullOrEmpty(loc) || !File.Exists(loc))
                {
                    continue;
                }

                try
                {
                    refs.Add(new AnalyzerFileReference(loc, new BasicAnalyzerAssemblyLoader()));
                }
                catch
                {
                }
            }

            return refs;
        }

        private sealed class BasicAnalyzerAssemblyLoader : IAnalyzerAssemblyLoader
        {
            private readonly HashSet<string> loaded =
                new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            public void AddDependencyLocation(string fullPath)
            {
            }

            public Assembly LoadFromPath(string fullPath)
            {
                if (!this.loaded.Add(fullPath))
                {
                    return null;
                }

                return Assembly.LoadFrom(fullPath);
            }
        }

        private static async Task<List<Diagnostic>> GetStyleCopDiagnosticsAsync(Document doc, CancellationToken token)
        {
            Compilation compilation =
                await doc.Project.GetCompilationAsync(token).ConfigureAwait(false);

            if (compilation == null)
            {
                return new List<Diagnostic>();
            }

            ImmutableArray<DiagnosticAnalyzer> analyzers =
                cachedAnalyzers != null
                    ? cachedAnalyzers.ToImmutableArray()
                    : ImmutableArray<DiagnosticAnalyzer>.Empty;

            if (analyzers.Length == 0)
            {
                return new List<Diagnostic>();
            }

            CompilationWithAnalyzers cwa =
                compilation.WithAnalyzers(analyzers, doc.Project.AnalyzerOptions);

            ImmutableArray<Diagnostic> diags =
                await cwa.GetAnalyzerDiagnosticsAsync(token).ConfigureAwait(false);

            return diags.ToList();
        }

        private static async Task<IReadOnlyList<CodeAction>> GetFixActionsAsync(
            Document doc,
            CodeFixProvider provider,
            Diagnostic diag,
            CancellationToken token)
        {
            var actions = new List<CodeAction>();

            var context = new CodeFixContext(
                doc,
                diag,
                (action, _) => actions.Add(action),
                token);

            await provider.RegisterCodeFixesAsync(context).ConfigureAwait(false);
            return actions;
        }

        private static async Task<Document> ApplyCodeActionAsync(
            Document doc,
            CodeAction action,
            CancellationToken token)
        {
            IReadOnlyList<CodeActionOperation> operations =
                await action.GetOperationsAsync(token).ConfigureAwait(false);

            ApplyChangesOperation applyOp =
                operations.OfType<ApplyChangesOperation>().FirstOrDefault();

            if (applyOp == null)
            {
                return doc;
            }

            Solution newSolution = applyOp.ChangedSolution;
            Document newDoc = newSolution.GetDocument(doc.Id);
            return newDoc ?? doc;
        }

        private static bool IsEnabledByEditorConfig(Document doc, Diagnostic d)
        {
            if (d.Severity == DiagnosticSeverity.Hidden)
            {
                return false;
            }

            SyntaxTree tree = d.Location.SourceTree;
            if (tree == null)
            {
                return true;
            }

            AnalyzerConfigOptionsProvider provider =
                doc.Project.AnalyzerOptions.AnalyzerConfigOptionsProvider;

            AnalyzerConfigOptions options = provider.GetOptions(tree);

            string sev;
            if (options.TryGetValue("dotnet_diagnostic." + d.Id + ".severity", out sev))
            {
                return !sev.Equals("none", StringComparison.OrdinalIgnoreCase);
            }

            return true;
        }

        private static int Bucket(string id)
        {
            if (id.StartsWith("SA12", StringComparison.OrdinalIgnoreCase))
            {
                return 0;
            }

            if (id.StartsWith("SA10", StringComparison.OrdinalIgnoreCase) ||
                id.StartsWith("SA15", StringComparison.OrdinalIgnoreCase))
            {
                return 1;
            }

            if (id.StartsWith("SA13", StringComparison.OrdinalIgnoreCase))
            {
                return 2;
            }

            return 3;
        }

        private static bool IsXmlDocRelated(string id)
        {
            return id.StartsWith("SA16", StringComparison.OrdinalIgnoreCase);
        }

        private static bool EnsureTrailingNewline(ITextBuffer buffer, ITextSnapshot snapshot, string text)
        {
            if (text.EndsWith(Environment.NewLine, StringComparison.Ordinal))
            {
                return false;
            }

            string newText = text + Environment.NewLine;

            using (ITextEdit edit = buffer.CreateEdit())
            {
                edit.Replace(0, snapshot.Length, newText);
                edit.Apply();
            }

            return true;
        }

        private static string PostProcessFixedText(string text, string filePath)
        {
            if (string.IsNullOrEmpty(text))
            {
                return text;
            }

            string updated = MoveUsingsOutsideNamespaces(text);

            updated = EnsureFileHeader(updated, filePath);

            if (GeneralOptions.Instance != null &&
                GeneralOptions.Instance.RegenerateXmlDocComments)
            {
                updated = RegenerateXmlDocComments(updated);
            }

            return updated;
        }

        private static string MoveUsingsOutsideNamespaces(string text)
        {
            SyntaxTree tree = CSharpSyntaxTree.ParseText(text);
            CompilationUnitSyntax root = tree.GetCompilationUnitRoot();

            SyntaxTriviaList headerTrivia = ExtractFileHeaderTrivia(root);

            var collector = new NamespaceUsingCollector();
            CompilationUnitSyntax updatedRoot = (CompilationUnitSyntax)collector.Visit(root);

            if (collector.CollectedUsings.Count == 0)
            {
                return text;
            }

            List<UsingDirectiveSyntax> rootUsings = updatedRoot.Usings
                .Select(u => u.WithLeadingTrivia(SyntaxTriviaList.Empty))
                .ToList();

            var seen = new HashSet<string>(
                rootUsings.Select(u => u.ToString()),
                StringComparer.Ordinal);

            foreach (UsingDirectiveSyntax usingDirective in collector.CollectedUsings)
            {
                UsingDirectiveSyntax sanitized = SanitizeUsingDirective(usingDirective)
                    .WithLeadingTrivia(SyntaxTriviaList.Empty);

                if (seen.Add(sanitized.ToString()))
                {
                    rootUsings.Add(sanitized);
                }
            }

            headerTrivia = NormalizeEndsWithSingleBlankLine(headerTrivia);

            EnsureBlankLineAfterLastUsing(rootUsings);

            updatedRoot = updatedRoot
                .WithLeadingTrivia(headerTrivia)
                .WithUsings(SyntaxFactory.List(rootUsings));

            return updatedRoot.ToFullString();
        }

        private static string EnsureFileHeader(string text, string filePath)
        {
            GeneralOptions options = GeneralOptions.Instance;
            if (options == null ||
                !options.EnableFileHeader ||
                string.IsNullOrWhiteSpace(options.FileHeaderTemplate))
            {
                return text;
            }

            SyntaxTree tree = CSharpSyntaxTree.ParseText(text);
            CompilationUnitSyntax root = tree.GetCompilationUnitRoot();

            SyntaxTriviaList headerTrivia;
            SyntaxTriviaList remainderTrivia;
            bool hasExistingHeader = TryExtractExistingHeaderTrivia(
                root.GetLeadingTrivia(),
                out headerTrivia,
                out remainderTrivia);

            if (hasExistingHeader && !options.OverwriteExistingHeader)
            {
                return text;
            }

            remainderTrivia = RemoveLeadingWhitespaceAndEol(remainderTrivia);

            string newline = DetectNewLine(text);
            SyntaxTriviaList newHeaderTrivia = CreateHeaderTrivia(
                options.FileHeaderTemplate,
                filePath,
                newline);

            SyntaxTriviaList composedTrivia = newHeaderTrivia.AddRange(remainderTrivia);

            CompilationUnitSyntax updatedRoot = root.WithLeadingTrivia(composedTrivia);
            return updatedRoot.ToFullString();
        }

        private static SyntaxTriviaList CreateHeaderTrivia(string template, string filePath, string newline)
        {
            string normalizedTemplate = NormalizeTemplate(template, newline);
            string headerWithTokens = ReplaceHeaderTokens(normalizedTemplate, filePath);
            string headerText = EnsureTrailingBlankLine(headerWithTokens, newline);

            return SyntaxFactory.ParseLeadingTrivia(headerText);
        }

        private static string NormalizeTemplate(string template, string newline)
        {
            if (string.IsNullOrEmpty(template))
            {
                return string.Empty;
            }

            string normalized = template
                .Replace("\r\n", "\n")
                .Replace("\r", "\n");

            string[] lines = normalized.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                lines[i] = lines[i].TrimStart(' ', '\t');
            }

            return string.Join(newline, lines);
        }

        private static string ReplaceHeaderTokens(string template, string filePath)
        {
            string fileName = string.IsNullOrEmpty(filePath) ? string.Empty : Path.GetFileName(filePath);
            string year = DateTime.Now.Year.ToString(CultureInfo.InvariantCulture);
            string user = Environment.UserName ?? string.Empty;
            string company = GetCompanyName();

            return template
                .Replace("{year}", year)
                .Replace("{user}", user)
                .Replace("{file}", fileName)
                .Replace("{company}", company);
        }

        private static string EnsureTrailingBlankLine(string headerText, string newline)
        {
            if (string.IsNullOrEmpty(headerText))
            {
                return string.Empty;
            }

            string trimmed = headerText.TrimEnd();
            return trimmed + newline + newline;
        }

        private static bool TryExtractExistingHeaderTrivia(
            SyntaxTriviaList leadingTrivia,
            out SyntaxTriviaList headerTrivia,
            out SyntaxTriviaList remainderTrivia)
        {
            var headerItems = new List<SyntaxTrivia>();
            bool sawComment = false;
            int index = 0;

            for (; index < leadingTrivia.Count; index++)
            {
                SyntaxTrivia trivia = leadingTrivia[index];
                if (IsHeaderTrivia(trivia))
                {
                    headerItems.Add(trivia);
                    if (IsCommentTrivia(trivia))
                    {
                        sawComment = true;
                    }

                    continue;
                }

                break;
            }

            headerTrivia = SyntaxFactory.TriviaList(headerItems);
            remainderTrivia = SyntaxFactory.TriviaList(leadingTrivia.Skip(index));
            return sawComment;
        }

        private static bool IsHeaderTrivia(SyntaxTrivia trivia)
        {
            return trivia.IsKind(SyntaxKind.WhitespaceTrivia) ||
                   trivia.IsKind(SyntaxKind.EndOfLineTrivia) ||
                   IsCommentTrivia(trivia);
        }

        private static bool IsCommentTrivia(SyntaxTrivia trivia)
        {
            return trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) ||
                   trivia.IsKind(SyntaxKind.MultiLineCommentTrivia) ||
                   trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) ||
                   trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia);
        }

        private static string DetectNewLine(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return Environment.NewLine;
            }

            return text.IndexOf("\r\n", StringComparison.Ordinal) >= 0 ? "\r\n" : "\n";
        }

        private static string GetCompanyName()
        {
            Assembly executingAssembly = Assembly.GetExecutingAssembly();
            if (executingAssembly == null)
            {
                return string.Empty;
            }

            AssemblyCompanyAttribute attribute = executingAssembly.GetCustomAttribute<AssemblyCompanyAttribute>();
            return attribute?.Company ?? "PlaceholderCompany";
        }

        private static void EnsureBlankLineAfterLastUsing(List<UsingDirectiveSyntax> usings)
        {
            if (usings == null || usings.Count == 0)
            {
                return;
            }

            int lastIndex = usings.Count - 1;
            UsingDirectiveSyntax lastUsing = usings[lastIndex];

            SyntaxTriviaList trailing = lastUsing.GetTrailingTrivia();

            trailing = RemoveTerminalWhitespaceAndEol(trailing);

            trailing = trailing
                .Add(SyntaxFactory.ElasticCarriageReturnLineFeed)
                .Add(SyntaxFactory.ElasticCarriageReturnLineFeed);

            usings[lastIndex] = lastUsing.WithTrailingTrivia(trailing);
        }

        private static SyntaxTriviaList NormalizeEndsWithSingleBlankLine(SyntaxTriviaList trivia)
        {
            if (trivia.Count == 0)
            {
                return trivia;
            }

            trivia = RemoveTerminalWhitespaceAndEol(trivia);

            trivia = trivia
                .Add(SyntaxFactory.ElasticCarriageReturnLineFeed)
                .Add(SyntaxFactory.ElasticCarriageReturnLineFeed);

            return trivia;
        }

        private static SyntaxTriviaList RemoveTerminalWhitespaceAndEol(SyntaxTriviaList trivia)
        {
            if (trivia.Count == 0)
            {
                return trivia;
            }

            int end = trivia.Count - 1;

            while (end >= 0)
            {
                SyntaxTrivia t = trivia[end];

                if (t.IsKind(SyntaxKind.WhitespaceTrivia) ||
                    t.IsKind(SyntaxKind.EndOfLineTrivia))
                {
                    end--;
                    continue;
                }

                break;
            }

            if (end == trivia.Count - 1)
            {
                return trivia;
            }

            var kept = new List<SyntaxTrivia>();
            for (int i = 0; i <= end; i++)
            {
                kept.Add(trivia[i]);
            }

            return SyntaxFactory.TriviaList(kept);
        }

        private static SyntaxTriviaList RemoveLeadingWhitespaceAndEol(SyntaxTriviaList trivia)
        {
            if (trivia.Count == 0)
            {
                return trivia;
            }

            int start = 0;
            while (start < trivia.Count)
            {
                SyntaxTrivia t = trivia[start];
                if (t.IsKind(SyntaxKind.WhitespaceTrivia) ||
                    t.IsKind(SyntaxKind.EndOfLineTrivia))
                {
                    start++;
                    continue;
                }

                break;
            }

            if (start == 0)
            {
                return trivia;
            }

            var kept = new List<SyntaxTrivia>();
            for (int i = start; i < trivia.Count; i++)
            {
                kept.Add(trivia[i]);
            }

            return SyntaxFactory.TriviaList(kept);
        }

        private static SyntaxTriviaList ExtractFileHeaderTrivia(CompilationUnitSyntax root)
        {
            SyntaxTriviaList header = root.GetLeadingTrivia();

            if (root.Usings.Count > 0)
            {
                UsingDirectiveSyntax firstUsing = root.Usings[0];
                SyntaxTriviaList usingLeading = firstUsing.GetLeadingTrivia();

                if (usingLeading.Any(t =>
                        t.IsKind(SyntaxKind.SingleLineCommentTrivia) ||
                        t.IsKind(SyntaxKind.MultiLineCommentTrivia) ||
                        t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) ||
                        t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia)))
                {
                    header = header.AddRange(usingLeading);
                }
            }

            return header;
        }

        private static SyntaxTriviaList EnsureEndsWithBlankLine(SyntaxTriviaList trivia)
        {
            if (trivia.Count == 0)
            {
                return trivia;
            }

            SyntaxTrivia last = trivia[trivia.Count - 1];
            if (!last.IsKind(SyntaxKind.EndOfLineTrivia))
            {
                trivia = trivia.Add(SyntaxFactory.ElasticCarriageReturnLineFeed);
            }

            trivia = trivia.Add(SyntaxFactory.ElasticCarriageReturnLineFeed);
            return trivia;
        }

        private static UsingDirectiveSyntax SanitizeUsingDirective(UsingDirectiveSyntax directive)
        {
            UsingDirectiveSyntax trimmed = directive.WithLeadingTrivia(SyntaxTriviaList.Empty);

            if (!trimmed.GetTrailingTrivia().Any(t => t.IsKind(SyntaxKind.EndOfLineTrivia)))
            {
                trimmed = trimmed.WithTrailingTrivia(
                    trimmed.GetTrailingTrivia().Add(SyntaxFactory.ElasticCarriageReturnLineFeed));
            }

            return trimmed;
        }

        private static string RegenerateXmlDocComments(string text)
        {
            SyntaxTree tree = CSharpSyntaxTree.ParseText(text);
            CompilationUnitSyntax root = tree.GetCompilationUnitRoot();

            string newline = DetectNewLine(text);

            var rewriter = new XmlDocRegenerator(newline);
            CompilationUnitSyntax updatedRoot = (CompilationUnitSyntax)rewriter.Visit(root);

            if (!rewriter.HasChanges)
            {
                return text;
            }

            return updatedRoot.ToFullString();
        }

        private sealed class NamespaceUsingCollector : CSharpSyntaxRewriter
        {
            public List<UsingDirectiveSyntax> CollectedUsings { get; } =
                new List<UsingDirectiveSyntax>();

            public override SyntaxNode VisitNamespaceDeclaration(NamespaceDeclarationSyntax node)
            {
                if (node.Usings.Count > 0)
                {
                    CollectedUsings.AddRange(node.Usings);
                    node = (NamespaceDeclarationSyntax)node.RemoveNodes(
                        node.Usings,
                        SyntaxRemoveOptions.KeepNoTrivia);
                }

                return base.VisitNamespaceDeclaration(node);
            }

            public override SyntaxNode VisitFileScopedNamespaceDeclaration(
                FileScopedNamespaceDeclarationSyntax node)
            {
                if (node.Usings.Count > 0)
                {
                    CollectedUsings.AddRange(node.Usings);
                    node = (FileScopedNamespaceDeclarationSyntax)node.RemoveNodes(
                        node.Usings,
                        SyntaxRemoveOptions.KeepNoTrivia);
                }

                return base.VisitFileScopedNamespaceDeclaration(node);
            }
        }

        private sealed class XmlDocRegenerator : CSharpSyntaxRewriter
        {
            private readonly string newline;

            public XmlDocRegenerator(string newline)
            {
                this.newline = newline;
            }

            public bool HasChanges { get; private set; }

            public override SyntaxNode VisitClassDeclaration(ClassDeclarationSyntax node)
            {
                node = (ClassDeclarationSyntax)base.VisitClassDeclaration(node);
                return ApplyDocs(node, CreateTypeDoc(node.Identifier.Text, "class", node.TypeParameterList));
            }

            public override SyntaxNode VisitStructDeclaration(StructDeclarationSyntax node)
            {
                node = (StructDeclarationSyntax)base.VisitStructDeclaration(node);
                return ApplyDocs(node, CreateTypeDoc(node.Identifier.Text, "struct", node.TypeParameterList));
            }

            public override SyntaxNode VisitRecordDeclaration(RecordDeclarationSyntax node)
            {
                node = (RecordDeclarationSyntax)base.VisitRecordDeclaration(node);

                string descriptor =
                    node.ClassOrStructKeyword.IsKind(SyntaxKind.StructKeyword)
                        ? "record struct"
                        : "record";

                return ApplyDocs(node, CreateTypeDoc(node.Identifier.Text, descriptor, node.TypeParameterList));
            }

            public override SyntaxNode VisitInterfaceDeclaration(InterfaceDeclarationSyntax node)
            {
                node = (InterfaceDeclarationSyntax)base.VisitInterfaceDeclaration(node);

                DocCommentInfo info =
                    CreateTypeDoc(node.Identifier.Text, "interface", node.TypeParameterList);

                if (info != null)
                {
                    info.Summary = "Defines the " + node.Identifier.Text + " interface.";
                }

                return ApplyDocs(node, info);
            }

            public override SyntaxNode VisitEnumDeclaration(EnumDeclarationSyntax node)
            {
                node = (EnumDeclarationSyntax)base.VisitEnumDeclaration(node);

                return ApplyDocs(node, new DocCommentInfo
                {
                    Summary = "Specifies the " + node.Identifier.Text + " enumeration.",
                });
            }

            public override SyntaxNode VisitDelegateDeclaration(DelegateDeclarationSyntax node)
            {
                node = (DelegateDeclarationSyntax)base.VisitDelegateDeclaration(node);

                if (!HasAccessibleModifier(node.Modifiers))
                {
                    return node;
                }

                var info = new DocCommentInfo
                {
                    Summary = "Represents the " + node.Identifier.Text + " delegate.",
                };

                AddTypeParameterDocs(info, node.TypeParameterList);
                AddParameterDocs(info, node.ParameterList);

                if (!IsVoid(node.ReturnType))
                {
                    info.ReturnsText = "The " + node.Identifier.Text + " result.";
                }

                return ApplyDocs(node, info);
            }

            public override SyntaxNode VisitConstructorDeclaration(ConstructorDeclarationSyntax node)
            {
                node = (ConstructorDeclarationSyntax)base.VisitConstructorDeclaration(node);

                if (!HasAccessibleModifier(node.Modifiers) && !node.Modifiers.Any(SyntaxKind.StaticKeyword))
                {
                    return node;
                }

                string typeName = node.Identifier.Text;
                string parentKind = GetContainingTypeDescriptor(node.Parent);

                string summary =
                    node.Modifiers.Any(SyntaxKind.StaticKeyword)
                        ? "Initializes static members of the " + typeName + " " + parentKind + "."
                        : "Initializes a new instance of the " + typeName + " " + parentKind + ".";

                var info = new DocCommentInfo
                {
                    Summary = summary,
                };

                AddParameterDocs(info, node.ParameterList);
                return ApplyDocs(node, info);
            }

            public override SyntaxNode VisitDestructorDeclaration(DestructorDeclarationSyntax node)
            {
                return node;
            }

            public override SyntaxNode VisitMethodDeclaration(MethodDeclarationSyntax node)
            {
                node = (MethodDeclarationSyntax)base.VisitMethodDeclaration(node);

                if (!HasAccessibleModifier(node.Modifiers))
                {
                    return node;
                }

                var info = new DocCommentInfo
                {
                    Summary = "Executes the " + node.Identifier.Text + " operation.",
                };

                AddTypeParameterDocs(info, node.TypeParameterList);
                AddParameterDocs(info, node.ParameterList);

                if (!IsVoid(node.ReturnType))
                {
                    info.ReturnsText = "The " + node.Identifier.Text + " result.";
                }

                return ApplyDocs(node, info);
            }

            public override SyntaxNode VisitPropertyDeclaration(PropertyDeclarationSyntax node)
            {
                node = (PropertyDeclarationSyntax)base.VisitPropertyDeclaration(node);

                if (!HasAccessibleModifier(node.Modifiers))
                {
                    return node;
                }

                bool hasGet;
                bool hasSet;
                GetAccessorKinds(node.AccessorList, out hasGet, out hasSet);

                string summary;
                if (hasGet && hasSet)
                {
                    summary = "Gets or sets the " + node.Identifier.Text + ".";
                }
                else if (hasGet)
                {
                    summary = "Gets the " + node.Identifier.Text + ".";
                }
                else
                {
                    summary = "Sets the " + node.Identifier.Text + ".";
                }

                return ApplyDocs(node, new DocCommentInfo { Summary = summary });
            }

            public override SyntaxNode VisitIndexerDeclaration(IndexerDeclarationSyntax node)
            {
                node = (IndexerDeclarationSyntax)base.VisitIndexerDeclaration(node);

                if (!HasAccessibleModifier(node.Modifiers))
                {
                    return node;
                }

                bool hasGet;
                bool hasSet;
                GetAccessorKinds(node.AccessorList, out hasGet, out hasSet);

                string summary;
                if (hasGet && hasSet)
                {
                    summary = "Gets or sets the element at the specified index.";
                }
                else if (hasGet)
                {
                    summary = "Gets the element at the specified index.";
                }
                else
                {
                    summary = "Sets the element at the specified index.";
                }

                var info = new DocCommentInfo { Summary = summary };
                AddParameterDocs(info, node.ParameterList);
                return ApplyDocs(node, info);
            }

            public override SyntaxNode VisitEventDeclaration(EventDeclarationSyntax node)
            {
                node = (EventDeclarationSyntax)base.VisitEventDeclaration(node);

                if (!HasAccessibleModifier(node.Modifiers))
                {
                    return node;
                }

                return ApplyDocs(node, new DocCommentInfo
                {
                    Summary = "Occurs when the " + node.Identifier.Text + " event is raised.",
                });
            }

            public override SyntaxNode VisitEventFieldDeclaration(EventFieldDeclarationSyntax node)
            {
                node = (EventFieldDeclarationSyntax)base.VisitEventFieldDeclaration(node);

                if (!HasAccessibleModifier(node.Modifiers))
                {
                    return node;
                }

                string name =
                    node.Declaration != null &&
                    node.Declaration.Variables.Count > 0
                        ? node.Declaration.Variables[0].Identifier.Text
                        : "event";

                return ApplyDocs(node, new DocCommentInfo
                {
                    Summary = "Occurs when the " + name + " event is raised.",
                });
            }

            public override SyntaxNode VisitFieldDeclaration(FieldDeclarationSyntax node)
            {
                node = (FieldDeclarationSyntax)base.VisitFieldDeclaration(node);

                if (!HasAccessibleModifier(node.Modifiers))
                {
                    return node;
                }

                VariableDeclaratorSyntax variable =
                    node.Declaration != null && node.Declaration.Variables.Count > 0
                        ? node.Declaration.Variables[0]
                        : null;

                string name = variable != null ? variable.Identifier.Text : "value";

                return ApplyDocs(node, new DocCommentInfo
                {
                    Summary = "Represents the " + name + " value.",
                });
            }

            private static bool HasAccessibleModifier(SyntaxTokenList modifiers)
            {
                return modifiers.Any(SyntaxKind.PublicKeyword) ||
                       modifiers.Any(SyntaxKind.InternalKeyword) ||
                       modifiers.Any(SyntaxKind.ProtectedKeyword);
            }

            private static bool IsVoid(TypeSyntax returnType)
            {
                if (returnType == null)
                {
                    return true;
                }

                PredefinedTypeSyntax predefined = returnType as PredefinedTypeSyntax;
                if (predefined != null &&
                    predefined.Keyword.IsKind(SyntaxKind.VoidKeyword))
                {
                    return true;
                }

                return false;
            }

            private static string GetContainingTypeDescriptor(SyntaxNode parent)
            {
                if (parent is ClassDeclarationSyntax)
                {
                    return "class";
                }

                if (parent is StructDeclarationSyntax)
                {
                    return "struct";
                }

                if (parent is RecordDeclarationSyntax)
                {
                    return "record";
                }

                return "type";
            }

            private static bool HasExistingXmlDoc(SyntaxTriviaList leading)
            {
                foreach (SyntaxTrivia trivia in leading)
                {
                    if (trivia.GetStructure() is DocumentationCommentTriviaSyntax)
                    {
                        return true;
                    }
                }

                return false;
            }

            private static string GetIndentation(SyntaxTriviaList triviaList)
            {
                string text = triviaList.ToFullString();
                int lastNewline = text.LastIndexOf('\n');

                if (lastNewline >= 0)
                {
                    string indent = text.Substring(lastNewline + 1);
                    return indent.Replace("\r", string.Empty);
                }

                return text.Replace("\r", string.Empty);
            }

            private static void GetAccessorKinds(
                AccessorListSyntax accessorList,
                out bool hasGet,
                out bool hasSet)
            {
                if (accessorList == null)
                {
                    hasGet = true;
                    hasSet = false;
                    return;
                }

                hasGet = false;
                hasSet = false;

                foreach (AccessorDeclarationSyntax accessor in accessorList.Accessors)
                {
                    if (accessor.IsKind(SyntaxKind.GetAccessorDeclaration))
                    {
                        hasGet = true;
                    }
                    else if (accessor.IsKind(SyntaxKind.SetAccessorDeclaration))
                    {
                        hasSet = true;
                    }
                }
            }

            private static SyntaxTriviaList TrimLeadingBlankLines(SyntaxTriviaList leading)
            {
                int i = 0;
                bool seenNonWhitespace = false;

                for (; i < leading.Count; i++)
                {
                    var t = leading[i];
                    if (t.IsKind(SyntaxKind.WhitespaceTrivia) ||
                        t.IsKind(SyntaxKind.EndOfLineTrivia))
                    {
                        continue;
                    }

                    seenNonWhitespace = true;
                    break;
                }

                if (!seenNonWhitespace)
                {
                    return leading;
                }

                var kept = new List<SyntaxTrivia>();
                bool eolKept = false;

                for (int j = 0; j < i; j++)
                {
                    var t = leading[j];
                    if (t.IsKind(SyntaxKind.EndOfLineTrivia))
                    {
                        if (!eolKept)
                        {
                            kept.Add(t);
                            eolKept = true;
                        }
                    }
                    else if (t.IsKind(SyntaxKind.WhitespaceTrivia))
                    {
                    }
                    else
                    {
                        kept.Add(t);
                    }
                }

                for (int j = i; j < leading.Count; j++)
                {
                    kept.Add(leading[j]);
                }

                return SyntaxFactory.TriviaList(kept);
            }

            private static SyntaxTriviaList CreateFixedPrefix(SyntaxNode node)
            {
                SyntaxToken firstToken = node.GetFirstToken(includeZeroWidth: true);
                SyntaxToken prevToken = firstToken.GetPreviousToken(includeZeroWidth: true);

                bool prevIsOpenBrace =
                    prevToken.IsKind(SyntaxKind.OpenBraceToken) ||
                    prevToken.IsKind(SyntaxKind.None);

                int requiredEol = prevIsOpenBrace ? 1 : 2;

                var list = new List<SyntaxTrivia>();
                for (int i = 0; i < requiredEol; i++)
                {
                    list.Add(SyntaxFactory.ElasticCarriageReturnLineFeed);
                }

                return SyntaxFactory.TriviaList(list);
            }

            private static SyntaxTriviaList RemoveLeadingWhitespaceAndEndOfLines(SyntaxTriviaList leading)
            {
                if (leading.Count == 0)
                {
                    return leading;
                }

                int start = 0;

                while (start < leading.Count)
                {
                    SyntaxTrivia t = leading[start];

                    if (t.IsKind(SyntaxKind.WhitespaceTrivia) ||
                        t.IsKind(SyntaxKind.EndOfLineTrivia))
                    {
                        start++;
                        continue;
                    }

                    break;
                }

                if (start == 0)
                {
                    return leading;
                }

                var kept = new List<SyntaxTrivia>();
                for (int i = start; i < leading.Count; i++)
                {
                    kept.Add(leading[i]);
                }

                return SyntaxFactory.TriviaList(kept);
            }

            private static SyntaxTriviaList EnsureBlankLineBeforeDoc(SyntaxNode node, SyntaxTriviaList leading)
            {
                SyntaxToken firstToken = node.GetFirstToken(includeZeroWidth: true);
                SyntaxToken prevToken = firstToken.GetPreviousToken(includeZeroWidth: true);

                bool prevIsOpenBrace = prevToken.IsKind(SyntaxKind.OpenBraceToken) || prevToken.IsKind(SyntaxKind.None);

                int requiredEol = prevIsOpenBrace ? 1 : 2;

                int i = 0;
                while (i < leading.Count && leading[i].IsKind(SyntaxKind.WhitespaceTrivia))
                {
                    i++;
                }

                int eolCount = 0;
                int j = i;
                while (j < leading.Count && leading[j].IsKind(SyntaxKind.EndOfLineTrivia))
                {
                    eolCount++;
                    j++;
                }

                if (eolCount == requiredEol)
                {
                    return leading;
                }

                var kept = new List<SyntaxTrivia>();

                for (int k = 0; k < requiredEol; k++)
                {
                    kept.Add(SyntaxFactory.ElasticCarriageReturnLineFeed);
                }

                for (int k = j; k < leading.Count; k++)
                {
                    kept.Add(leading[k]);
                }

                return SyntaxFactory.TriviaList(kept);
            }

            private T ApplyDocs<T>(T node, DocCommentInfo info)
       where T : SyntaxNode
            {
                if (info == null || string.IsNullOrWhiteSpace(info.Summary))
                {
                    return node;
                }

                SyntaxTriviaList leading = node.GetLeadingTrivia();

                if (HasExistingXmlDoc(leading))
                {
                    return node;
                }

                string indent = GetIndentation(leading);

                string commentText = BuildDocComment(indent, info);
                SyntaxTriviaList docTrivia = SyntaxFactory.ParseLeadingTrivia(commentText);

                SyntaxToken firstToken = node.GetFirstToken(includeZeroWidth: true);
                SyntaxToken prevToken = firstToken.GetPreviousToken(includeZeroWidth: true);

                bool prevIsOpenBrace =
                    prevToken.IsKind(SyntaxKind.OpenBraceToken) ||
                    prevToken.IsKind(SyntaxKind.None);

                int prefixCount = prevIsOpenBrace ? 1 : 2;

                var prefixList = new List<SyntaxTrivia>();
                for (int i = 0; i < prefixCount; i++)
                {
                    prefixList.Add(SyntaxFactory.ElasticCarriageReturnLineFeed);
                }

                SyntaxTriviaList prefix = SyntaxFactory.TriviaList(prefixList);

                SyntaxTriviaList leadingAfterDoc = RemoveLeadingWhitespaceAndEndOfLines(leading);

                SyntaxTriviaList newLeading = prefix.AddRange(docTrivia).AddRange(leadingAfterDoc);

                HasChanges = true;
                return node.WithLeadingTrivia(newLeading);
            }

            private string BuildDocComment(string indent, DocCommentInfo info)
            {
                var sb = new StringBuilder();

                AppendDocLine(sb, indent, "/// <summary>");
                AppendDocLine(sb, indent, "/// " + info.Summary.Trim());
                AppendDocLine(sb, indent, "/// </summary>");

                foreach (TypeParamDoc typeParam in info.TypeParameters)
                {
                    string line =
                        "/// <typeparam name=\"" + typeParam.Name + "\">" +
                        typeParam.Description +
                        "</typeparam>";

                    AppendDocLine(sb, indent, line);
                }

                foreach (ParamDoc param in info.Parameters)
                {
                    string line =
                        "/// <param name=\"" + param.Name + "\">" +
                        param.Description +
                        "</param>";

                    AppendDocLine(sb, indent, line);
                }

                if (!string.IsNullOrWhiteSpace(info.ReturnsText))
                {
                    AppendDocLine(sb, indent, "/// <returns>" + info.ReturnsText + "</returns>");
                }

                return sb.ToString();
            }

            private void AppendDocLine(StringBuilder sb, string indent, string line)
            {
                sb.Append(indent);
                sb.Append(line);
                sb.Append(newline);
            }

            private DocCommentInfo CreateTypeDoc(
                string identifier,
                string descriptor,
                TypeParameterListSyntax typeParameters)
            {
                if (string.IsNullOrWhiteSpace(identifier))
                {
                    return null;
                }

                var info = new DocCommentInfo
                {
                    Summary = "Represents the " + identifier + " " + descriptor + ".",
                };

                AddTypeParameterDocs(info, typeParameters);
                return info;
            }

            private void AddTypeParameterDocs(
                DocCommentInfo info,
                TypeParameterListSyntax typeParams)
            {
                if (typeParams == null)
                {
                    return;
                }

                foreach (TypeParameterSyntax param in typeParams.Parameters)
                {
                    string name = param.Identifier.Text;
                    if (string.IsNullOrEmpty(name))
                    {
                        continue;
                    }

                    info.TypeParameters.Add(new TypeParamDoc
                    {
                        Name = name,
                        Description = "The " + name + " type parameter.",
                    });
                }
            }

            private void AddParameterDocs(
                DocCommentInfo info,
                ParameterListSyntax parameters)
            {
                if (parameters == null)
                {
                    return;
                }

                AddParameterDocs(info, parameters.Parameters);
            }

            private void AddParameterDocs(
                DocCommentInfo info,
                BracketedParameterListSyntax parameters)
            {
                if (parameters == null)
                {
                    return;
                }

                AddParameterDocs(info, parameters.Parameters);
            }

            private void AddParameterDocs(
                DocCommentInfo info,
                SeparatedSyntaxList<ParameterSyntax> parameters)
            {
                if (parameters.Count == 0)
                {
                    return;
                }

                foreach (ParameterSyntax parameter in parameters)
                {
                    string name = parameter.Identifier.Text;
                    if (string.IsNullOrEmpty(name))
                    {
                        continue;
                    }

                    info.Parameters.Add(new ParamDoc
                    {
                        Name = name,
                        Description = "The " + name + " parameter.",
                    });
                }
            }

            private sealed class DocCommentInfo
            {
                public string Summary { get; set; }

                public List<ParamDoc> Parameters { get; } =
                    new List<ParamDoc>();

                public List<TypeParamDoc> TypeParameters { get; } =
                    new List<TypeParamDoc>();

                public string ReturnsText { get; set; }
            }

            private sealed class ParamDoc
            {
                public string Name { get; set; }

                public string Description { get; set; }
            }

            private sealed class TypeParamDoc
            {
                public string Name { get; set; }

                public string Description { get; set; }
            }
        }
    }
}
