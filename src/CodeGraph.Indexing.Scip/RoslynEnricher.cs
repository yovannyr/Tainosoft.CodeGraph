using CodeGraph.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Security.Cryptography;
using System.Text;
namespace CodeGraph.Indexing.Scip;

/// <summary>Enrich only trusted, already-created compilations. Never runs MSBuild or project code.</summary>
public static class RoslynEnricher
{
    public static GraphSnapshot AddCalls(GraphSnapshot graph,Compilation compilation,CancellationToken ct=default)
    {
        if(compilation.GetDiagnostics(ct).Any(d=>d.Severity==DiagnosticSeverity.Error))
            throw new InvalidDataException("A compilation with errors cannot supply call evidence.");
        var relationships=graph.Relationships.ToHashSet();
        var byPath=graph.Occurrences.ToLookup(o=>o.Path,StringComparer.Ordinal);
        var docs=graph.Documents.ToDictionary(d=>d.Path,StringComparer.Ordinal);
        foreach(var tree in compilation.SyntaxTrees)
        {
            ct.ThrowIfCancellationRequested();
            if(!docs.TryGetValue(tree.FilePath,out var document))continue;
            // Accept only exact UTF-8 bytes represented by the supplied compilation.
            var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(tree.GetText(ct).ToString())));
            if(!hash.Equals(document.Sha256,StringComparison.OrdinalIgnoreCase))continue;
            var model=compilation.GetSemanticModel(tree);
            string? Key(SyntaxToken token,bool definition)
            {
                var span=tree.GetLineSpan(token.Span,ct);
                var range=new SourceRange(span.StartLinePosition.Line,span.StartLinePosition.Character,span.EndLinePosition.Line,span.EndLinePosition.Character);
                var keys=byPath[tree.FilePath].Where(o=>o.IsDefinition==definition&&o.Range==range).Select(o=>o.SymbolKey).Distinct().Take(2).ToArray();
                return keys.Length==1?keys[0]:null;
            }
            foreach(var call in tree.GetRoot(ct).DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if(model.GetSymbolInfo(call,ct).Symbol is not IMethodSymbol callee||callee.MethodKind is MethodKind.DelegateInvoke or MethodKind.LocalFunction)continue;
                // Do not attribute calls nested in lambdas/local functions to the containing method.
                var enclosing=call.Ancestors().FirstOrDefault(n=>n is MethodDeclarationSyntax or LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax or ConstructorDeclarationSyntax or AccessorDeclarationSyntax);
                if(enclosing is not MethodDeclarationSyntax caller||model.GetDeclaredSymbol(caller,ct) is not IMethodSymbol)continue;
                var name=call.Expression switch {MemberAccessExpressionSyntax m=>m.Name.Identifier,SimpleNameSyntax n=>n.Identifier,_=>default};
                if(name.RawKind==0)continue;
                var from=Key(caller.Identifier,true);var to=Key(name,false);
                if(from is not null&&to is not null)relationships.Add(new(from,to,"CALLS"));
            }
        }
        return graph with {Relationships=relationships.ToArray(),Analyzer=graph.Analyzer+" + Roslyn static calls"};
    }
}
