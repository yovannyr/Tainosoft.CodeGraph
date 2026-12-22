using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CodeGraph.Domain;
using CodeGraph.Application;
using CodeGraph.Indexing.Scip;

namespace CodeGraph.Cli;

public static class WorktreeRefresh
{
    private static bool Relevant(string p) => (new[]{".cs",".csx",".rs",".csproj",".sln",".slnx",".props",".targets",".toml",".lock",".json",".editorconfig",".globalconfig",".config",".rsp",".yml",".yaml",".bpmn"}.Any(e=>p.EndsWith(e,StringComparison.OrdinalIgnoreCase)) || new[]{".gitignore",".gitmodules","rust-toolchain","Makefile","Dockerfile"}.Contains(p.Split('/')[^1],StringComparer.OrdinalIgnoreCase))
        && !p.Split('/').Any(s=>new[]{".git","bin","obj","target","node_modules",".vs"}.Contains(s,StringComparer.OrdinalIgnoreCase))
        && !p.Split('/').Any(s=>s.Equals(".env",StringComparison.OrdinalIgnoreCase)||s.Contains("secret",StringComparison.OrdinalIgnoreCase)||s.Contains("credential",StringComparison.OrdinalIgnoreCase));
    private static async Task<string> Git(string root,CancellationToken ct,params string[] args)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var psi=new ProcessStartInfo("git"){WorkingDirectory=root,RedirectStandardOutput=true,RedirectStandardError=true,UseShellExecute=false,CreateNoWindow=true,StandardOutputEncoding=new UTF8Encoding(false,true)};
        psi.Environment.Remove("GIT_DIR");psi.Environment.Remove("GIT_WORK_TREE");psi.Environment.Remove("GIT_INDEX_FILE");
        psi.Environment.Remove("GIT_CONFIG_COUNT");psi.Environment.Remove("GIT_CONFIG_PARAMETERS");
        foreach(var arg in args) psi.ArgumentList.Add(arg);
        using var p=Process.Start(psi)??throw new InvalidOperationException("Git unavailable.");
        try {
            var err=DrainErrorAsync(p.StandardError,timeout.Token);
            var text=new StringBuilder();var buffer=new char[8192];int n;
            while((n=await p.StandardOutput.ReadAsync(buffer,timeout.Token))>0)
            { if(text.Length+n>8*1024*1024)throw new InvalidDataException("Git manifest exceeds limit.");text.Append(buffer,0,n); }
            await p.WaitForExitAsync(timeout.Token);await err;
            if(p.ExitCode!=0) throw new InvalidOperationException("Git worktree inspection failed.");
            return text.ToString();
        } finally {if(!p.HasExited)p.Kill(entireProcessTree:true);}
    }
    private static async Task DrainErrorAsync(StreamReader reader,CancellationToken ct)
    {
        // Drain without retaining potentially sensitive or unbounded Git diagnostics.
        var buffer=new char[4096];
        while(await reader.ReadAsync(buffer,ct)>0) {}
    }
    public static async Task<WorktreeManifest> CaptureAsync(string root,CancellationToken ct)
    {
        var top=Path.TrimEndingDirectorySeparator(Path.GetFullPath((await Git(root,ct,"rev-parse","--show-toplevel")).TrimEnd('\r','\n')));
        if(!string.Equals(top,root,OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal))throw new InvalidOperationException("Register the Git worktree root.");
        var commit=(await Git(root,ct,"rev-parse","HEAD")).Trim();
        var paths=(await Git(root,ct,"ls-files","-z","--cached")).Split('\0',StringSplitOptions.RemoveEmptyEntries).Where(Relevant).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if(paths.Length>100_000)throw new InvalidDataException("Too many tracked files.");
        var files=new List<ManifestFile>();
        foreach(var relative in paths)
        {
            ct.ThrowIfCancellationRequested();
            try {
                var full=ScipImporter.SafeSourcePath(root,relative);
                await using var stream=File.OpenRead(full);
                if(stream.Length>4*1024*1024)throw new InvalidDataException("Tracked source/config exceeds 4 MiB.");
                using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer=new byte[8192];long length=0;int n;
                while((n=await stream.ReadAsync(buffer,ct))>0)
                {
                    length+=n;
                    if(length>4*1024*1024)throw new InvalidDataException("Tracked source/config exceeds 4 MiB.");
                    hash.AppendData(buffer,0,n);
                }
                files.Add(new(relative,Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant()));
            } catch(FileNotFoundException){files.Add(new(relative,null));}
              catch(DirectoryNotFoundException){files.Add(new(relative,null));}
        }
        var fingerprint=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new{commit,files})))).ToLowerInvariant();
        return new(commit,fingerprint,files);
    }
    public static async Task<object> RunAsync(ICodeGraphStore store,Repository repo,string artifact,CancellationToken ct,string? roslynManifest=null,
        bool verifyRustLineEndings=false)
    {
        var previous=await store.StatusAsync(repo.Id,ct);
        var old=previous is null?null:await store.ManifestAsync(repo.Id,previous.SnapshotId,ct);
        var before=await CaptureAsync(repo.Root,ct);
        var changes=ManifestDiff.Compare(old,before);
        var allowed=before.Files.Where(f=>f.Sha256!=null).Select(f=>f.Path).ToHashSet(StringComparer.Ordinal);
        var graph=await ScipImporter.ImportAsync(repo,artifact,ct,allowed);
        if(roslynManifest is not null) graph=await RoslynProjectManifest.EnrichAsync(graph,repo,roslynManifest,ct);
        var verified = verifyRustLineEndings && roslynManifest is null && previous is not null && old is not null
            && previous.ArtifactSha256 == graph.ArtifactSha256 && previous.WorktreeFingerprint != before.Fingerprint
            && await RustLineEndings.VerifyAsync(repo.Root, previous, old, before, graph, ct);
        var after=await CaptureAsync(repo.Root,ct);
        if(before.Fingerprint!=after.Fingerprint)throw new InvalidOperationException("Worktree changed while importing; regenerate the artifact.");
        if(previous?.ArtifactSha256==graph.ArtifactSha256 && previous.WorktreeFingerprint==before.Fingerprint && previous.Analyzer==graph.Analyzer)
            return new{status="unchanged",snapshot=previous,changes};
        if(previous?.ArtifactSha256==graph.ArtifactSha256 && previous.WorktreeFingerprint!=before.Fingerprint && !verified)
            throw new InvalidOperationException("Worktree changed but artifact bytes did not; regenerate the complete semantic index.");
        var hashes=before.Files.ToDictionary(f=>f.Path,f=>f.Sha256,StringComparer.Ordinal);
        if(graph.Documents.Any(d=>hashes.GetValueOrDefault(d.Path)!=d.Sha256))throw new InvalidOperationException("Source changed during import.");
        await store.PublishIfCurrentAsync(graph with{Manifest=before},previous?.SnapshotId,ct);
        return new{status="published",snapshot=await store.SnapshotAsync(repo.Id,graph.Id,ct),changes,
            warning="Full semantic regeneration required; unchanged semantic fact buckets reused by PostgreSQL, changed facts imported."};
    }
}
