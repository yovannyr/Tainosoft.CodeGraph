using CodeGraph.Domain;
namespace CodeGraph.Mcp;
public sealed record ImpactHop(string SymbolKey,int Depth,IReadOnlyList<RelationshipFact> Reason);
public static class BoundedTraversal
{
    public static async Task<(IReadOnlyList<ImpactHop> Hops,bool Truncated)> Walk(string root,int depth,int limit,
        Func<string,int,Task<IReadOnlyList<RelationshipFact>>> fetch,bool reverse,CancellationToken ct)
    {
        depth=Math.Clamp(depth,1,3);limit=Math.Clamp(limit,1,20);
        var seen=new HashSet<string>(StringComparer.Ordinal){root};
        var queue=new Queue<ImpactHop>();queue.Enqueue(new(root,0,[]));
        var result=new List<ImpactHop>();bool truncated=false;
        while(queue.TryDequeue(out var current))
        {
            ct.ThrowIfCancellationRequested();
            if(current.Depth>=depth)continue;
            var rows=await fetch(current.SymbolKey,limit+1);
            if(rows.Count>limit)truncated=true;
            foreach(var edge in rows.Take(limit))
            {
                var next=reverse?edge.From:edge.To;
                if(!seen.Add(next))continue;
                if(result.Count>=limit)return(result,true);
                var hop=new ImpactHop(next,current.Depth+1,[..current.Reason,edge]);
                result.Add(hop);queue.Enqueue(hop);
            }
        }
        return(result,truncated);
    }
}
