using CodeGraph.Server;
using Xunit;
public class ServerTokenTests
{
    [Fact]
    public void RequiresValidBearer()
    {
        Assert.Throws<ArgumentException>(()=>new ServerToken(null));
        Assert.Throws<ArgumentException>(()=>new ServerToken("short"));
        var secret=new string('x',32);var token=new ServerToken(secret);
        Assert.True(token.Matches("Bearer "+secret));
        Assert.False(token.Matches(secret));Assert.False(token.Matches("Bearer "+secret+"x"));Assert.False(token.Matches(null));
    }
}
