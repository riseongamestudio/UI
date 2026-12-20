using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace RiseOn.UI.Generator {
    [ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(UIOwnershipCodeFix)), Shared]
    public sealed class UIOwnershipCodeFix : CodeFixProvider {
        public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create("RISEONUI102");
        public override FixAllProvider GetFixAllProvider() => null;

        public override async Task RegisterCodeFixesAsync(CodeFixContext context) {
            var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
            var declaration = root.FindNode(context.Span).FirstAncestorOrSelf<LocalDeclarationStatementSyntax>();
            // Only introduce disposal at an existing, unambiguous lexical lifetime boundary.
            // Earlier declarations can have pending hide transitions or later ownership transfers.
            if (declaration == null || declaration.Declaration.Variables.Count != 1 || !declaration.UsingKeyword.IsKind(SyntaxKind.None)
                || declaration.Parent is not BlockSyntax block || block.Statements.LastOrDefault() != declaration
                || declaration.Declaration.Variables[0].Initializer?.Value is not AwaitExpressionSyntax) return;
            var model = await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
            var local = model.GetDeclaredSymbol(declaration.Declaration.Variables[0], context.CancellationToken) as ILocalSymbol;
            var disposable = model.Compilation.GetTypeByMetadataName("System.IDisposable");
            if (local == null || disposable == null || !local.Type.AllInterfaces.Any(type => SymbolEqualityComparer.Default.Equals(type, disposable))
                && !SymbolEqualityComparer.Default.Equals(local.Type, disposable)) return;
            context.RegisterCodeFix(CodeAction.Create("Dispose the element at the end of this scope", _ => Task.FromResult(
                context.Document.WithSyntaxRoot(root.ReplaceNode(declaration, declaration.WithUsingKeyword(
                    SyntaxFactory.Token(declaration.GetLeadingTrivia(), SyntaxKind.UsingKeyword, SyntaxFactory.TriviaList(SyntaxFactory.Space)))
                    .WithDeclaration(declaration.Declaration.WithoutLeadingTrivia())))), "RiseOn.UI.Using"), context.Diagnostics);
        }
    }
}