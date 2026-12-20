using CodeGraph.Domain;
using CodeGraph.Mcp;
using Xunit;
public class ImpactTests
{
    [Fact]
    public async Task TraversalTerminatesOnCycleAndTracksEvidence()
    {
        RelationshipFact[] edges=[new("B","A","CALLS"),new("C","B","CALLS"),new("A","C","CALLS")];
        var (hops,truncated)=await BoundedTraversal.Walk("A",3,20,(k,n)=>Task.FromResult<IReadOnlyList<RelationshipFact>>(edges.Where(e=>e.To==k).Take(n).ToArray()),true,default);
        Assert.Equal(new[]{"B","C"},hops.Select(h=>h.SymbolKey));Assert.Equal(2,hops[1].Reason.Count);Assert.False(truncated);
    }
}
