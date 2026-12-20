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
        var positions=graph.Occurrences.GroupBy(o=>(o.Path,o.Range,o.IsDefinition))
            .ToDictionary(g=>g.Key,g=>g.Select(o=>o.SymbolKey).Distinct(StringComparer.Ordinal).Take(2).ToArray());
        var docs=graph.Documents.ToDictionary(d=>d.Path,StringComparer.Ordinal);
        var verifiedTrees=new Dictionary<SyntaxTree,bool>();
        bool Matches(SyntaxTree tree)
        {
            if(verifiedTrees.TryGetValue(tree,out var match))return match;
            match=docs.TryGetValue(tree.FilePath,out var document)&&Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(tree.GetText(ct).ToString()))).Equals(document.Sha256,StringComparison.OrdinalIgnoreCase);
            verifiedTrees.Add(tree,match);
            return match;
        }
        string? Key(SyntaxToken token,bool definition)
        {
            var tree=token.SyntaxTree;
            if(tree is null||!Matches(tree))return null;
            var span=tree.GetLineSpan(token.Span,ct);
            var range=new SourceRange(span.StartLinePosition.Line,span.StartLinePosition.Character,span.EndLinePosition.Line,span.EndLinePosition.Character);
            return positions.TryGetValue((tree.FilePath,range,definition),out var keys)&&keys.Length==1?keys[0]:null;
        }
        string? DeclarationKey(IMethodSymbol method)
        {
            var keys=method.OriginalDefinition.DeclaringSyntaxReferences.Select(r=>r.GetSyntax(ct))
                .OfType<MethodDeclarationSyntax>().Select(m=>Key(m.Identifier,true)).Where(k=>k is not null).Distinct(StringComparer.Ordinal).Take(2).ToArray();
            return keys.Length==1?keys[0]:null;
        }
        foreach(var tree in compilation.SyntaxTrees)
        {
            ct.ThrowIfCancellationRequested();
            if(!Matches(tree))continue;
            var model=compilation.GetSemanticModel(tree);
            foreach(var declaration in tree.GetRoot(ct).DescendantNodes().OfType<MethodDeclarationSyntax>())
            {
                ct.ThrowIfCancellationRequested();
                if(model.GetDeclaredSymbol(declaration,ct) is not IMethodSymbol method||Key(declaration.Identifier,true) is not { } from)continue;
                void Add(IMethodSymbol target,string kind)
                {
                    if(DeclarationKey(target) is { } to&&from!=to)relationships.Add(new(from,to,kind));
                }
                if(method.OverriddenMethod is { } overridden)Add(overridden,"OVERRIDES");
                foreach(var target in method.ExplicitInterfaceImplementations)Add(target,"IMPLEMENTS");
                foreach(var iface in method.ContainingType.AllInterfaces)
                foreach(var target in iface.GetMembers(method.Name).OfType<IMethodSymbol>())
                    if(method.ContainingType.FindImplementationForInterfaceMember(target) is IMethodSymbol implementation
                       &&SymbolEqualityComparer.Default.Equals(implementation.OriginalDefinition,method.OriginalDefinition))
                        Add(target,"IMPLEMENTS");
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
                if(from is null||to is null)continue;
                // When the callee declaration is available in this compilation, cross-check its exact
                // SCIP definition key. Mismatching semantic bindings must not become call edges.
                if(callee.OriginalDefinition.DeclaringSyntaxReferences.Length>0&&DeclarationKey(callee)!=to)continue;
                relationships.Add(new(from,to,"CALLS"));
            }
        }
        return graph with {Relationships=relationships.ToArray(),Analyzer=graph.Analyzer+" + Roslyn static semantic relationships"};
    }
}
