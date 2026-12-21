using CodeGraph.Domain;
using CodeGraph.Indexing.Scip;
using Google.Protobuf;
using Scip;
using ScipIndex = Scip.Index;

namespace CodeGraph.UnitTests;
public sealed class ImportTests
{
    [Fact]
    public void TypedRangeTakesPrecedence()
    {
        var occurrence = new Occurrence { SingleLineRange = new() { Line = 2, StartCharacter = 3, EndCharacter = 5 } };
        Assert.Equal(new SourceRange(2,3,2,5), ScipImporter.DecodeRange(occurrence));
    }
    [Fact]
    public void LegacyRangeAndInvalidRange()
    {
#pragma warning disable CS0612, CS0618
        var occurrence = new Occurrence();
        occurrence.Range.Add(new[] { 1, 2, 4, 5 });
        Assert.Equal(new SourceRange(1,2,4,5), ScipImporter.DecodeRange(occurrence));
        occurrence.Range.Clear();
#pragma warning restore CS0612, CS0618
        Assert.Throws<InvalidDataException>(() => ScipImporter.DecodeRange(occurrence));
    }
    [Theory]
    [InlineData("../Secret.cs")]
    [InlineData("/tmp/Secret.cs")]
    [InlineData("obj/Secret.cs")]
    [InlineData("C:/Secret.cs")]
    public void RejectsUnsafePaths(string path) => Assert.Throws<InvalidDataException>(() => ScipImporter.SafeSourcePath(Path.GetTempPath(),path));

    [Theory]
    [InlineData(PositionEncoding.Utf8CodeUnitOffsetFromLineStart, 4, 5)]
    [InlineData(PositionEncoding.Utf16CodeUnitOffsetFromLineStart, 2, 3)]
    [InlineData(PositionEncoding.Utf32CodeUnitOffsetFromLineStart, 1, 2)]
    public void NormalizesUnicodeColumns(PositionEncoding encoding, int start, int end)
    {
        Assert.Equal(new SourceRange(0,2,0,3),
            ScipImporter.NormalizeRange(new SourceRange(0,start,0,end), ["🚀M"], encoding));
    }

    [Fact]
    public void RejectsRangesSplittingUnicodeOrExceedingDocument()
    {
        Assert.Throws<InvalidDataException>(()=>ScipImporter.NormalizeRange(new(0,1,0,2), ["🚀M"], PositionEncoding.Utf8CodeUnitOffsetFromLineStart));
        Assert.Throws<InvalidDataException>(()=>ScipImporter.NormalizeRange(new(0,0,1,1), ["M"], PositionEncoding.Utf16CodeUnitOffsetFromLineStart));
    }

    [Theory]
    [InlineData("scip-dotnet", "A.cs", PositionEncoding.Utf16CodeUnitOffsetFromLineStart)]
    [InlineData("rust-analyzer", "a.rs", PositionEncoding.Utf8CodeUnitOffsetFromLineStart)]
    public async Task NativePathsMatchGitBeforeFilteringAndStayInsideRoot(
        string analyzer, string file, PositionEncoding encoding)
    {
        var root = Directory.CreateTempSubdirectory("tcg-path-").FullName;
        if (OperatingSystem.IsMacOS() && root.StartsWith("/var/")) root = "/private" + root;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "Core"));
            await File.WriteAllTextAsync(Path.Combine(root, "Core", file), "// example");
            var repo = new Repository(Guid.NewGuid(), root);
            var artifact = Path.Combine(root, "index.scip");
            var index = new ScipIndex { Metadata = new() {
                ProjectRoot = new Uri(root + Path.DirectorySeparatorChar).AbsoluteUri,
                ToolInfo = new() { Name = analyzer }
            }};
            index.Documents.Add(new Document {
                RelativePath = Path.Combine("Core", file), PositionEncoding = encoding
            });
            await File.WriteAllBytesAsync(artifact, index.ToByteArray());
            var graph = await ScipImporter.ImportAsync(repo, artifact,
                allowedPaths: new HashSet<string> { "Core/" + file });
            Assert.Equal("Core/" + file, Assert.Single(graph.Documents).Path);
            index.Documents[0].RelativePath = @"..\" + file;
            await File.WriteAllBytesAsync(artifact, index.ToByteArray());
            await Assert.ThrowsAsync<InvalidDataException>(() => ScipImporter.ImportAsync(repo, artifact));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task ImportsOverloadsCrossDocumentReferencesAndScopesLocals()
    {
        var temp = Path.GetTempPath();
        if (OperatingSystem.IsMacOS() && temp.StartsWith("/var/")) temp = "/private" + temp;
        var root = Path.Combine(temp,"tcg-test-"+Guid.NewGuid());
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root,"A.cs"),"// 🚀\r\nclass A {}\r\n");
            await File.WriteAllTextAsync(Path.Combine(root,"B.cs"),"// second\r\nclass B {}\r\n");
            const string first = "scip-dotnet nuget Fixture 1.0 A#M().";
            const string second = "scip-dotnet nuget Fixture 1.0 A#M(+1).";
            static Occurrence Occ(string symbol,int roles) => new() { Symbol=symbol, SymbolRoles=roles, SingleLineRange=new(){ Line=1,StartCharacter=0,EndCharacter=1 } };
            var index = new ScipIndex { Metadata = new() { ProjectRoot = new Uri(root+Path.DirectorySeparatorChar).AbsoluteUri, ToolInfo=new(){Name="synthetic test"} } };
            index.Documents.Add(new Document { RelativePath="A.cs", Language="csharp", Symbols={ new SymbolInformation { Symbol=first,DisplayName="M" },new SymbolInformation{Symbol=second,DisplayName="M"} }, Occurrences={Occ(first,1),Occ(second,1),Occ("local 0",1)} });
            index.Documents.Add(new Document { RelativePath="B.cs", Language="csharp", Occurrences={Occ(first,0),Occ("local 0",1)} });
            var file=Path.Combine(root,"test.scip");
            await File.WriteAllBytesAsync(file,index.ToByteArray());
            var graph=await ScipImporter.ImportAsync(new Repository(Guid.NewGuid(),root),file);
            Assert.Equal(2,graph.Documents.Count);
            Assert.Equal(4,graph.Symbols.Count);
            Assert.Equal(2,graph.Occurrences.Count(x=>x.SymbolKey==first));
            Assert.Equal(1,graph.Occurrences.Count(x=>x.SymbolKey==first && !x.IsDefinition));
            Assert.Equal(2,graph.Symbols.Count(x=>x.Key.EndsWith(":local 0")));
            Assert.All(graph.Documents,x=>Assert.Equal(64,x.Sha256.Length));
        }
        finally { Directory.Delete(root,true); }
    }
    [Fact]
    public async Task RejectsMalformedProtobufAndOversizedCompositeKey()
    {
        var temp=Path.GetTempPath();
        if(OperatingSystem.IsMacOS()&&temp.StartsWith("/var/"))temp="/private"+temp;
        var root=Path.Combine(temp,"tcg-bounded-"+Guid.NewGuid());Directory.CreateDirectory(root);
        try {
            var artifact=Path.Combine(root,"test.scip");
            var repo=new Repository(Guid.NewGuid(),root);
            await File.WriteAllBytesAsync(artifact,[0xff,0xff]);
            await Assert.ThrowsAsync<InvalidDataException>(()=>ScipImporter.ImportAsync(repo,artifact));
            await File.WriteAllTextAsync(Path.Combine(root,"A.cs"),"M");
            var index=new ScipIndex{Metadata=new(){ProjectRoot=new Uri(root+Path.DirectorySeparatorChar).AbsoluteUri}};
            index.Documents.Add(new Document{RelativePath="A.cs",Language="csharp",Occurrences={new Occurrence{
                Symbol=new string('x',1025),SymbolRoles=1,SingleLineRange=new(){Line=0,StartCharacter=0,EndCharacter=1}}}});
            await File.WriteAllBytesAsync(artifact,index.ToByteArray());
            await Assert.ThrowsAsync<InvalidDataException>(()=>ScipImporter.ImportAsync(repo,artifact));
        } finally {Directory.Delete(root,true);}
    }
}
