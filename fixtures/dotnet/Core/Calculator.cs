namespace Fixture.Core;
public interface ICalculator { int Add(int a,int b); }
public sealed class Calculator : ICalculator
{
    public int Add(int a,int b) => a+b;
    public string Add(string a,string b) => a+b;
}
