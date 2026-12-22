using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using CodeGraph.Cli;
using CodeGraph.Domain;
using CodeGraph.Storage.Turso;
using Google.Protobuf;

namespace CodeGraph.UnitTests;

public sealed class RustLineEndingsTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("tcg-eol-").FullName;
    private static readonly string Artifact = Hash("artifact"u8.ToArray());
    private static readonly SnapshotStatus Previous = new(Guid.NewGuid(), "docs", "rust-analyzer 1.100.1",
        DateTime.UnixEpoch, 1, 0, 0, Artifact, "abc", "before");
    private static readonly GraphSnapshot Graph = new(Guid.NewGuid(), Guid.NewGuid(), "new-docs",
        Previous.Analyzer, Artifact, [new("lib.rs", "rust", "hash", 10, "utf16")], [], [], []);

    public RustLineEndingsTests()
    {
        if (OperatingSystem.IsMacOS() && root.StartsWith("/var/", StringComparison.Ordinal)) root = "/private" + root;
    }

    public void Dispose()
    {
        if (OperatingSystem.IsWindows())
            foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(root, true);
    }

    [Fact]
    public async Task RefreshPublishesOnlyVerifiedConversionAndKeepsLastGoodSnapshotOnRefusal()
    {
        async Task Git(params string[] args)
        {
            var info = new ProcessStartInfo("git") { WorkingDirectory = root, UseShellExecute = false };
            foreach (var arg in new[] { "-c", "user.name=CodeGraph Test", "-c", "user.email=test@example.invalid",
                "-c", "core.autocrlf=false", "-c", "commit.gpgsign=false",
                "-c", "core.hooksPath=" + Path.Combine(root, "empty-hooks") }.Concat(args))
                info.ArgumentList.Add(arg);
            using var process = Process.Start(info)!;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try { await process.WaitForExitAsync(timeout.Token); }
            finally { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            Assert.Equal(0, process.ExitCode);
        }

        Directory.CreateDirectory(Path.Combine(root, "empty-hooks"));
        await Git("init", "-q");
        var source = Path.Combine(root, "lib.rs");
        var cargo = Path.Combine(root, "Cargo.toml");
        const string lf = "fn f() {}\n", crlf = "fn f() {}\r\n";
        await File.WriteAllTextAsync(source, lf);
        await File.WriteAllTextAsync(cargo, "[package]\n");
        await Git("add", "lib.rs", "Cargo.toml");
        await Git("commit", "-qm", "fixture");

        var store = new TursoGraphStore(Path.Combine(root, "test.db"));
        await store.MigrateAsync(default);
        var repo = await store.RegisterAsync(root, default);
        var artifact = Path.Combine(root, "index.scip");
        var index = new Scip.Index
        {
            Metadata = new()
            {
                ProjectRoot = new Uri(root + Path.DirectorySeparatorChar).AbsoluteUri,
                ToolInfo = new() { Name = "rust-analyzer", Version = "1.100.1" }
            }
        };
        index.Documents.Add(new Scip.Document
        {
            RelativePath = "lib.rs", Language = "rust",
            PositionEncoding = Scip.PositionEncoding.Utf8CodeUnitOffsetFromLineStart
        });
        await File.WriteAllBytesAsync(artifact, index.ToByteArray());
        await WorktreeRefresh.RunAsync(store, repo, artifact, default);
        var first = (await store.StatusAsync(repo.Id, default))!;

        await File.WriteAllTextAsync(source, crlf);
        await Assert.ThrowsAsync<InvalidOperationException>(() => WorktreeRefresh.RunAsync(store, repo, artifact, default));
        Assert.Equal(first.SnapshotId, (await store.StatusAsync(repo.Id, default))!.SnapshotId);
        Task<object> VerifiedRefresh() => WorktreeRefresh.RunAsync(store, repo, artifact, default, verifyRustLineEndings: true);
        await VerifiedRefresh();
        var second = (await store.StatusAsync(repo.Id, default))!;
        Assert.NotEqual(first.SnapshotId, second.SnapshotId);
        Assert.Equal(first.ArtifactSha256, second.ArtifactSha256);
        Assert.Equal((await WorktreeRefresh.CaptureAsync(root, default)).Fingerprint, second.WorktreeFingerprint);
        Assert.Equal(Entry("lib.rs", crlf).Sha256, Assert.Single(await store.DocumentsAtAsync(repo.Id, second.SnapshotId, 10, default)).Sha256);

        await File.WriteAllTextAsync(source, "fn g() {}\n");
        await Assert.ThrowsAsync<InvalidOperationException>(VerifiedRefresh);
        Assert.Equal(second.SnapshotId, (await store.StatusAsync(repo.Id, default))!.SnapshotId);
        await File.WriteAllTextAsync(source, lf);
        await File.WriteAllTextAsync(cargo, "[package]\r\n");
        await Assert.ThrowsAsync<InvalidOperationException>(VerifiedRefresh);
        Assert.Equal(second.SnapshotId, (await store.StatusAsync(repo.Id, default))!.SnapshotId);
    }

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static ManifestFile Entry(string name, string text) => new(name, Hash(Encoding.UTF8.GetBytes(text)));

    private Task<bool> Verify(ManifestFile[] oldFiles, ManifestFile[] files, GraphSnapshot? graph = null,
        CancellationToken ct = default) =>
        RustLineEndings.VerifyAsync(root, Previous, new("abc", "before", oldFiles),
            new("def", "after", files), graph ?? Graph, ct);

    [Theory]
    [InlineData("\uFEFFfn f() {}\n// 🦀\n", "\uFEFFfn f() {}\r\n// 🦀\r\n", true)]
    [InlineData("// ü\r\nfn f() {}", "// ü\nfn f() {}", true)]
    [InlineData("fn f() {}\n", "fn g() {}\r\n", false)]
    [InlineData("fn f() {}\n", "fn f() {}\n", false)]
    [InlineData("a\nb\n", "a\r\nb\n", false)]
    [InlineData("a\r\nb\n", "a\nb\n", false)]
    [InlineData("a\nb\n", "a\rb\r\n", false)]
    [InlineData("a\nb\n", "a\r\nb", false)]
    [InlineData("a\0\n", "a\0\r\n", false)]
    public async Task OnlyExactWholeFileConversionsPass(string before, string after, bool expected)
    {
        await File.WriteAllBytesAsync(Path.Combine(root, "lib.rs"), Encoding.UTF8.GetBytes(after));
        Assert.Equal(expected, await Verify([Entry("lib.rs", before)], [Entry("lib.rs", after)]));
    }

    [Fact]
    public async Task RequiresSameRustArtifactManifestAndConfiguration()
    {
        var old = Entry("lib.rs", "x\n");
        var current = Entry("lib.rs", "x\r\n");
        var config = Entry("Cargo.toml", "version\n");
        var path = Path.Combine(root, "lib.rs");
        await File.WriteAllTextAsync(path, "x\r\n");
        Assert.True(await Verify([old, config], [current, config]));
        Assert.False(await Verify([old, config], [current, Entry("Cargo.toml", "version\r\n")]));
        Assert.False(await Verify([old, config], [current]));
        Assert.False(await Verify([old], [current, config]));
        Assert.False(await Verify([old, config], [current, new("other.rs", null)]));
        Assert.False(await Verify([old], [current], Graph with { ArtifactSha256 = "different" }));
        Assert.False(await Verify([old], [current], Graph with { Analyzer = "rust-analyzer 1.99" }));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Verify([old], [current], ct: new CancellationToken(true)));
        await File.WriteAllTextAsync(path, "new contents\r\n");
        Assert.False(await Verify([old], [current]));
    }

    [Fact]
    public async Task RejectsInvalidUtf8AndOversizedInput()
    {
        var path = Path.Combine(root, "lib.rs");
        byte[] current = [0xff, 13, 10];
        await File.WriteAllBytesAsync(path, current);
        Assert.False(await Verify([new("lib.rs", Hash([0xff, 10]))], [new("lib.rs", Hash(current))]));
        await File.WriteAllBytesAsync(path, new byte[4 * 1024 * 1024 + 1]);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Verify([Entry("lib.rs", "x\n")], [Entry("lib.rs", "x\r\n")]));
    }
}
