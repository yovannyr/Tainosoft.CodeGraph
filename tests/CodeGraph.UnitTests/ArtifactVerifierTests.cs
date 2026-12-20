using CodeGraph.Domain;
using CodeGraph.Indexing.Scip;
namespace CodeGraph.UnitTests;
public sealed class ArtifactVerifierTests
{
    [Fact]
    public void RequiresSameKeyAndDistinctOverloads()
    {
        SourceRange range=new(0,0,0,3);
        var graph=new GraphSnapshot(Guid.NewGuid(),Guid.NewGuid(),"fingerprint","fixture","artifact",[],[],
          [new("int","A.cs",range,1),new("int","B.cs",range,0),new("string","C.cs",range,1),new("string","D.cs",range,0)],[]);
        ExpectedSymbolGroup Group(string name,string definition,string reference)=>new(name,[new(definition,range,true),new(reference,range,false)]);
        Assert.All(ArtifactVerifier.Verify(graph,[Group("int","A.cs","B.cs"),Group("string","C.cs","D.cs")]),r=>Assert.True(r.Passed));
        Assert.False(Assert.Single(ArtifactVerifier.Verify(graph,[Group("wrong","A.cs","D.cs")])).Passed);
        Assert.False(ArtifactVerifier.Verify(graph,[Group("int","A.cs","B.cs"),Group("duplicate","A.cs","B.cs")])[1].Passed);
    }
}
