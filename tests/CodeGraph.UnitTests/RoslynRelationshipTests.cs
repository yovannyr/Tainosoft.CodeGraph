using CodeGraph.Domain;
using CodeGraph.Indexing.Scip;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Security.Cryptography;
using System.Text;
namespace CodeGraph.UnitTests;
public sealed class RoslynRelationshipTests
{
    [Fact]
    public void CompilerProvesInterfaceImplementationAndOverride()
    {
        const string text="interface I { void M(); } class Base { public virtual void M() {} } class Derived : Base, I { public override void M() {} }";
        var tree=CSharpSyntaxTree.ParseText(text,path:"Source.cs");
        var refs=((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Distinct().Select(p=>MetadataReference.CreateFromFile(p));
        var compilation=CSharpCompilation.Create("Fixture",[tree],refs,new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var model=compilation.GetSemanticModel(tree);
        var occurrences=tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Select(m=>{
            var symbol=(IMethodSymbol)model.GetDeclaredSymbol(m)!;
            var span=tree.GetLineSpan(m.Identifier.Span);
            return new OccurrenceFact(symbol.ContainingType.Name+".M","Source.cs",new(span.StartLinePosition.Line,span.StartLinePosition.Character,span.EndLinePosition.Line,span.EndLinePosition.Character),1);
        }).ToArray();
        var graph=new GraphSnapshot(Guid.NewGuid(),Guid.NewGuid(),"fixture","test","artifact",
            [new("Source.cs","csharp",Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))),text.Length,"Utf16CodeUnitOffsetFromLineStart")],
            occurrences.Select(o=>new SymbolFact(o.SymbolKey,o.SymbolKey,"Method","")).ToArray(),occurrences,[]);
        var enriched=RoslynEnricher.AddCalls(graph,compilation);
        Assert.Contains(new RelationshipFact("Derived.M","Base.M","OVERRIDES"),enriched.Relationships);
        Assert.Contains(new RelationshipFact("Derived.M","I.M","IMPLEMENTS"),enriched.Relationships);
        Assert.DoesNotContain(enriched.Relationships,r=>r.Kind=="CALLS");
        Assert.Empty(RoslynEnricher.AddCalls(graph with{Documents=[graph.Documents[0] with{Sha256="different"}]},compilation).Relationships);
    }
}
