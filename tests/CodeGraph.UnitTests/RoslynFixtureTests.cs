using CodeGraph.Domain;
using CodeGraph.Indexing.Scip;
using Google.Protobuf;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Scip;
using ScipIndex = Scip.Index;

namespace CodeGraph.UnitTests;

/// <summary>Independent compiler-derived SCIP fixture, not a compatibility test of scip-dotnet.</summary>
public sealed class RoslynFixtureTests
{
    [Fact]
    public async Task CompilerResolvedOverloadsSurviveScipImport()
    {
        var temp = Path.GetTempPath();
        if (OperatingSystem.IsMacOS() && temp.StartsWith("/var/")) temp = "/private" + temp;
        var root = Path.Combine(temp, "tcg-roslyn-" + Guid.NewGuid());
        Directory.CreateDirectory(root);
        try
        {
            var sources = new[] { "Calculator.cs", "Feature.cs", "AlternateCalculator.cs", "AlternateFeature.cs" };
            var trees = new List<SyntaxTree>();
            foreach (var name in sources)
            {
                var text = (await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "FixtureSources", name)))
                    .Replace("\r\n", "\n").Replace("\n", "\r\n");
                await File.WriteAllTextAsync(Path.Combine(root,name),text);
                trees.Add(CSharpSyntaxTree.ParseText(text,path:name));
            }
            var runtimeRefs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
                .Split(Path.PathSeparator).Distinct().Select(path => MetadataReference.CreateFromFile(path)).ToArray();
            var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary);
            var core = CSharpCompilation.Create("Fixture.Core", [trees[0],trees[2]], runtimeRefs, options);
            var consumer = CSharpCompilation.Create("Fixture.Consumer", [trees[1],trees[3]], runtimeRefs.Append<MetadataReference>(core.ToMetadataReference()), options);
            Assert.Empty(core.GetDiagnostics().Where(d=>d.Severity==DiagnosticSeverity.Error));
            Assert.Empty(consumer.GetDiagnostics().Where(d=>d.Severity==DiagnosticSeverity.Error));
            var index = new ScipIndex { Metadata = new() { ProjectRoot = new Uri(root+Path.DirectorySeparatorChar).AbsoluteUri,
                ToolInfo = new(){ Name = "TCG Roslyn compiler fixture", Version = typeof(CSharpCompilation).Assembly.GetName().Version!.ToString() } } };
            string Key(IMethodSymbol method) => $"scip-tcg nuget {method.ContainingAssembly.Name} 1.0 `{method.GetDocumentationCommentId()}`().";
            foreach (var (comp,tree) in new[] { (core,trees[0]), (consumer,trees[1]), (core,trees[2]), (consumer,trees[3]) })
            {
                var model = comp.GetSemanticModel(tree);
                var doc = new Document { RelativePath=tree.FilePath, Language="csharp", Text=tree.ToString(), PositionEncoding=PositionEncoding.Utf16CodeUnitOffsetFromLineStart };
                void Add(IMethodSymbol method, SyntaxToken token, int roles)
                {
                    var span=tree.GetLineSpan(token.Span).Span;
                    var key=Key(method);
                    doc.Occurrences.Add(new Occurrence { Symbol=key, SymbolRoles=roles, SingleLineRange=new(){Line=span.Start.Line,StartCharacter=span.Start.Character,EndCharacter=span.End.Character} });
                    if (roles==1) doc.Symbols.Add(new SymbolInformation { Symbol=key, DisplayName=method.Name });
                }
                foreach (var declared in tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
                    if (model.GetDeclaredSymbol(declared) is IMethodSymbol symbol) Add(symbol,declared.Identifier,1);
                foreach (var invocation in tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>())
                    if (invocation.Expression is MemberAccessExpressionSyntax member && model.GetSymbolInfo(invocation).Symbol is IMethodSymbol symbol)
                        Add(symbol,member.Name.Identifier,0);
                index.Documents.Add(doc);
            }
            var artifact=Path.Combine(root,"compiler.scip");
            await File.WriteAllBytesAsync(artifact,index.ToByteArray());
            var graph=await ScipImporter.ImportAsync(new Repository(Guid.NewGuid(),root),artifact);
            graph=RoslynEnricher.AddCalls(graph,consumer);
            var calls=graph.Relationships.Where(r=>r.Kind=="CALLS").ToArray();
            var manifest=Path.Combine(root,"roslyn.json");
            var paths=((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Distinct().Where(p=>p.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)).ToArray();
            await File.WriteAllTextAsync(manifest,System.Text.Json.JsonSerializer.Serialize(new[]{
                new RoslynProject("Fixture.Core",["Calculator.cs","AlternateCalculator.cs"],paths),
                new RoslynProject("Fixture.Consumer",["Feature.cs","AlternateFeature.cs"],paths,["Fixture.Core"])}));
            var original=await ScipImporter.ImportAsync(new Repository(graph.RepositoryId,root),artifact);
            var enriched=await RoslynProjectManifest.EnrichAsync(original,new Repository(graph.RepositoryId,root),manifest);
            Assert.Equal(calls.OrderBy(e=>e.To),enriched.Relationships.Where(r=>r.Kind=="CALLS").OrderBy(e=>e.To));
            Assert.Contains("manifest:",enriched.Analyzer);
            await File.AppendAllTextAsync(Path.Combine(root,"Feature.cs"),"// changed");
            await Assert.ThrowsAsync<InvalidDataException>(()=>RoslynProjectManifest.EnrichAsync(original,new Repository(graph.RepositoryId,root),manifest));
            await File.WriteAllTextAsync(Path.Combine(root,"Feature.cs"),trees[1].ToString());
            Assert.Equal(3,calls.Length);
            var expected=System.Text.Json.JsonSerializer.Deserialize<ExpectedSymbolGroup[]>(
                await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,"FixtureSources","expected-scip.json")),
                new System.Text.Json.JsonSerializerOptions{PropertyNameCaseInsensitive=true})!;
            // The test copies only source filenames into a temporary root. Preserve the independently
            // specified exact UTF-16 range and identity of each group.
            expected=expected.Select(g=>g with {Occurrences=g.Occurrences.Select(o=>o with {Path=Path.GetFileName(o.Path)}).ToArray()}).ToArray();
            Assert.Equal(3,expected.Length);
            Assert.All(ArtifactVerifier.Verify(graph,expected),result=>Assert.True(result.Passed,result.Error));
            var overloads=graph.Symbols.Where(s=>s.Key.Contains("Fixture.Core.Calculator.Add(")).ToArray();
            Assert.Equal(2,overloads.Length);
            foreach (var overload in overloads)
            {
                Assert.Single(calls,e=>e.To==overload.Key);
                var occurrences=graph.Occurrences.Where(x=>x.SymbolKey==overload.Key).ToArray();
                var definition=Assert.Single(occurrences,x=>x.IsDefinition);
                var reference=Assert.Single(occurrences,x=>!x.IsDefinition);
                Assert.Equal("Calculator.cs",definition.Path);
                Assert.Equal("Feature.cs",reference.Path);
                var line=(await File.ReadAllLinesAsync(Path.Combine(root,reference.Path)))[reference.Range.StartLine];
                Assert.Equal("Add",line[reference.Range.StartColumn..reference.Range.EndColumn]);
            }
        }
        finally { Directory.Delete(root,true); }
    }
}
