using CodeGraph.Domain;
using CodeGraph.Indexing.Scip;
using Google.Protobuf;
using Scip;
using Xunit;
public class RustImportTests
{
    [Fact]
    public async Task ImportsRustExplicitUtf8AndPreservesTraitRelationship()
    {
        var temp=Path.GetTempPath();
        if(OperatingSystem.IsMacOS()&&temp.StartsWith("/var/"))temp="/private"+temp;
        var root=Path.Combine(temp,"tcg-rust-"+Guid.NewGuid());Directory.CreateDirectory(root);
        try {
            await File.WriteAllTextAsync(Path.Combine(root,"lib.rs"),"// 🚀A\n");
            var index=new Scip.Index{Metadata=new(){ProjectRoot=new Uri(root+Path.DirectorySeparatorChar).AbsoluteUri,ToolInfo=new(){Name="synthetic rust test"}}};
            index.Documents.Add(new Document{RelativePath="lib.rs",Language="rust",PositionEncoding=PositionEncoding.Utf8CodeUnitOffsetFromLineStart,
                Symbols={new SymbolInformation{Symbol="impl",Relationships={new Relationship{Symbol="trait",IsImplementation=true}}}},
                Occurrences={new Occurrence{Symbol="impl",SymbolRoles=1,SingleLineRange=new(){Line=0,StartCharacter=7,EndCharacter=8}}}});
            var artifact=Path.Combine(root,"test.scip");await File.WriteAllBytesAsync(artifact,index.ToByteArray());
            var graph=await ScipImporter.ImportAsync(new(Guid.NewGuid(),root),artifact);
            Assert.Equal(new SourceRange(0,5,0,6),Assert.Single(graph.Occurrences).Range);
            Assert.Equal(new RelationshipFact("impl","trait","IMPLEMENTS"),Assert.Single(graph.Relationships));
            Assert.DoesNotContain(graph.Relationships,r=>r.Kind=="CALLS");
            index.Documents[0].PositionEncoding=PositionEncoding.UnspecifiedPositionEncoding;
            await File.WriteAllBytesAsync(artifact,index.ToByteArray());
            await Assert.ThrowsAsync<InvalidDataException>(()=>ScipImporter.ImportAsync(new(Guid.NewGuid(),root),artifact));
        } finally {Directory.Delete(root,true);}
    }
}
