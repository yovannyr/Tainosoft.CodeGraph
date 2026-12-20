using Fixture.Consumer;
using Xunit;
namespace Fixture.Tests;
public sealed class FeatureTests
{
    [Fact] public void Compute() => Assert.Equal(5,new Feature().Compute());
    [Fact] public void DistinctNamespace() => Assert.Equal(2,new AlternateFeature().Compute());
    [Fact] public void Join() => Assert.Equal("🚀 ok",new Feature().Join());
}
