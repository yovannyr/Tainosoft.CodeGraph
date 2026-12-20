namespace Fixture.Consumer;
public sealed class AlternateFeature
{
    public int Compute() => new Fixture.Alternate.Calculator().Add(5,3);
}
