namespace CodeGraph.Mcp;
public sealed class RepositoryAllowlist
{
    private readonly HashSet<Guid> allowed;
    public RepositoryAllowlist(IEnumerable<Guid> ids)
    {
        allowed = ids.ToHashSet();
        if (allowed.Count is <1 or >50 || allowed.Contains(Guid.Empty)) throw new ArgumentException("Provide 1–50 nonempty repository IDs.");
    }
    public bool Contains(Guid id) => allowed.Contains(id);
    public IReadOnlyList<Guid> Ids => allowed.Order().ToArray();
    public static RepositoryAllowlist Parse(string? value) => new((value ?? "").Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).Select(Guid.Parse));
}
