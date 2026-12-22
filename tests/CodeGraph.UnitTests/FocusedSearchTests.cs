using System.Security.Cryptography;
using System.Text;
using CodeGraph.Domain;
using CodeGraph.Mcp;

namespace CodeGraph.UnitTests;

public sealed class FocusedSearchTests : IDisposable
{
    private readonly string root;

    public FocusedSearchTests()
    {
        var temp = Path.GetTempPath();
        if (OperatingSystem.IsMacOS() && temp.StartsWith("/var/", StringComparison.Ordinal))
            temp = "/private" + temp;
        root = Directory.CreateDirectory(Path.Combine(temp, "tcg-focus-" + Guid.NewGuid())).FullName;
        Directory.CreateDirectory(Path.Combine(root, "src"));
    }

    public void Dispose() => Directory.Delete(root, true);

    private DocumentFact Write(string path, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        File.WriteAllBytes(Path.Combine(root, path), bytes);
        return new(path, path.EndsWith(".rs", StringComparison.Ordinal) ? "rust" : "csharp",
            Convert.ToHexString(SHA256.HashData(bytes)), bytes.Length, "Utf16CodeUnitOffsetFromLineStart");
    }

    private static string[] Lines(string text) => text.ReplaceLineEndings("\n").Split('\n');

    [Fact]
    public async Task CSharpSelectionIncludesDeclarationAndLocalGuardWithOriginalLineNumbers()
    {
        var text = """
            public sealed class Handlers
            {
                public int ReadSelection(int offset)
                {
                    Validate(offset);
                    return offset + 1;
                }

                private static void Validate(int offset)
                {
                    if (offset < 0)
                        throw new ArgumentOutOfRangeException(nameof(offset));
                }
            }
            """.ReplaceLineEndings("\r\n");
        var search = new FocusedSearch("ReadSelection");
        search.Add(Write("src/Handlers.cs", text), Lines(text), default);
        var result = await search.Render(root, 1024, false, default);
        Assert.False(result.Skipped);
        Assert.Contains("src/Handlers.cs\n", result.Text);
        Assert.Contains("3 public int ReadSelection(int offset)", result.Text);
        Assert.Contains("5 Validate(offset);", result.Text);
        Assert.Contains("9 private static void Validate(int offset)", result.Text);
        Assert.Contains("11 if (offset < 0)", result.Text);
        Assert.Contains("12 throw new ArgumentOutOfRangeException", result.Text);
    }

    [Fact]
    public async Task RustQualifiedLeadRequiresIndexedAndUnchangedDependency()
    {
        const string main = "pub fn load_packet(n: i32) -> i32 {\n    crate::parser::decode(n)\n}";
        const string helper = "pub fn decode(n: i32) -> i32 {\n    if n < 0 { return 7; }\n    n\n}";
        var search = new FocusedSearch("load_packet");
        search.Add(Write("src/lib.rs", main), Lines(main), default);
        var dependency = Write("src/parser.rs", helper);

        var limited = await search.Render(root, 1024, false, default);
        Assert.Contains("1 pub fn load_packet", limited.Text);
        Assert.DoesNotContain("src/parser.rs", limited.Text);
        Assert.DoesNotContain("return 7;", limited.Text);

        search.Add(dependency, Lines(helper), default);
        var complete = await search.Render(root, 1024, false, default);
        Assert.False(complete.Skipped);
        Assert.Contains("src/parser.rs", complete.Text);
        Assert.Contains("2 if n < 0 { return 7; }", complete.Text);

        Write(dependency.Path, helper.Replace("return 7;", "return 9;"));
        var changed = await search.Render(root, 1024, false, default);
        Assert.True(changed.Skipped);
        Assert.DoesNotContain("src/parser.rs", changed.Text);
        Assert.DoesNotContain("return 7;", changed.Text);
        Assert.DoesNotContain("return 9;", changed.Text);
    }

    [Fact]
    public async Task RankingCannotSubstituteCachedTextOrOverrideDigestAndSize()
    {
        const string source = "fn fetch_label() -> i32 {\n    123\n}";
        var doc = Write("src/labels.rs", source);
        var cached = Lines(source.Replace("123", "987"));
        var search = new FocusedSearch("fetch_label");
        search.Add(doc, cached, default);
        var verified = await search.Render(root, 512, false, default);
        Assert.Contains("2 123", verified.Text);
        Assert.DoesNotContain("987", verified.Text);
        foreach (var bad in new[]
                 {
                     doc with { Sha256 = new string('0', 64) },
                     doc with { ByteLength = doc.ByteLength - 1 }
                 })
        {
            var mismatch = new FocusedSearch("fetch_label");
            mismatch.Add(bad, cached, default);
            var rejected = await mismatch.Render(root, 512, false, default);
            Assert.True(rejected.Skipped);
            Assert.Empty(rejected.Text);
        }
    }

    [Theory]
    [InlineData(256)]
    [InlineData(512)]
    public async Task ExcerptsRespectBudgetWithoutSplittingSurrogatePairs(int budget)
    {
        // The second rocket straddles the 320-character single-line clipping boundary.
        var text = "fn describe_label() {\n    let unit = \"🚀\";\n    " +
                   "let note = \"".PadRight(319, 'x') + "🚀\";\n}";
        var search = new FocusedSearch("describe_label");
        search.Add(Write("src/labels.rs", text), Lines(text), default);
        var result = await search.Render(root, budget, false, default);
        Assert.True(result.Truncated);
        Assert.InRange(result.Text.Length, 1, budget);
        Assert.Contains("2 let unit = \"🚀\";", result.Text);
        Assert.DoesNotContain("\uFFFD", result.Text);
        _ = new UTF8Encoding(false, true).GetByteCount(result.Text);
    }

    [Fact]
    public async Task RankingAndRenderingHonorCancellation()
    {
        const string source = "fn fetch_label() {}";
        var doc = Write("src/labels.rs", source);
        var cancelled = new CancellationToken(true);
        var search = new FocusedSearch("fetch_label");
        Assert.ThrowsAny<OperationCanceledException>(() => search.Add(doc, Lines(source), cancelled));
        search.Add(doc, Lines(source), default);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            search.Render(root, 512, false, cancelled));
    }

    [Fact]
    public async Task DenseRustBodyKeepsFiltersAndStateMutations()
    {
        var lines = new[] { "impl Bucket {", "    pub fn update_average(&mut self) {", "        let x = values" }
            .Concat(Enumerable.Repeat("            .map(|pair| pair)", 24))
            .Concat(["            .filter(|pair| pair.valid());", "        self.values.clear();",
                "        sum += x;", "        self.store(sum);", "    }", "}"]).ToArray();
        var search = new FocusedSearch("update average");
        search.Add(Write("src/state.rs", string.Join("\n", lines)), lines, default);
        var result = await search.Render(root, 512, false, default);
        Assert.Contains("impl Bucket", result.Text);
        Assert.Contains(".filter(", result.Text);
        Assert.Contains(".clear();", result.Text);
        Assert.Contains("sum += x;", result.Text);
        Assert.InRange(result.Text.Length, 1, 512);
    }
}
