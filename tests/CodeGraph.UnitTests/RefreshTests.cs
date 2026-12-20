using CodeGraph.Domain;
namespace CodeGraph.UnitTests;
public sealed class RefreshTests
{
    [Fact]
    public void DetectsAddedModifiedDeletedAndRenameAsDeleteAdd()
    {
        var old=new WorktreeManifest("a","x",[new("A.cs","1"),new("B.cs","2"),new("C.cs","3")]);
        var next=new WorktreeManifest("b","y",[new("A.cs","4"),new("B.cs",null),new("D.cs","3")]);
        var diff=ManifestDiff.Compare(old,next);
        Assert.Equal(new[]{"D.cs"},diff.Added);
        Assert.Equal(new[]{"A.cs"},diff.Modified);
        Assert.Equal(new[]{"B.cs","C.cs"},diff.Deleted);
    }
}
