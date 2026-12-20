using Fixture.Core;
namespace Fixture.Consumer;
public sealed class Feature
{
    public int Compute() => new Calculator().Add(2,3);
    public string Join() { var emoji = "🚀"; return new Calculator().Add(emoji," ok"); }
}
