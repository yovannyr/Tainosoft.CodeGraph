using CodeGraph.Domain;
using CodeGraph.Storage.Postgres;
namespace CodeGraph.UnitTests;
public sealed class FactBucketsTests
{
    [Fact]
    public void OrderIndependentAndSemanticChangesInvalidate()
    {
        var a=new OccurrenceFact("A","Caller.cs",new(0,0,0,1),0);
        var b=new OccurrenceFact("B","Caller.cs",new(1,0,1,1),0);
        var first=Assert.Single(FactBuckets.Create(new[]{a,b},x=>x.Path));
        var reverse=Assert.Single(FactBuckets.Create(new[]{b,a},x=>x.Path));
        Assert.Equal(first.Hash,reverse.Hash);
        var changed=Assert.Single(FactBuckets.Create(new[]{a,b with{SymbolKey="C"}},x=>x.Path));
        Assert.NotEqual(first.Hash,changed.Hash);
        Assert.NotEqual(first.Hash,Assert.Single(FactBuckets.Create(new[]{a},x=>x.Path)).Hash);
    }
}
