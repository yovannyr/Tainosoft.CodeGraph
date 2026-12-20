using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CodeGraph.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CodeGraph.Indexing.Scip;

/// <summary>Explicit operator-supplied compilation description. No MSBuild, generators, analyzers or executable loading.</summary>
public sealed record RoslynProject(string AssemblyName, string[] Sources, string[] References,
    string[]? ProjectReferences = null, string[]? Defines = null, string LanguageVersion = "latest", bool AllowUnsafe = false);

public static class RoslynProjectManifest
{
    private static async Task<byte[]> ReadBoundedAsync(string path,int maximum,CancellationToken ct)
    {
        await using var input=File.OpenRead(path);
        if(input.Length>maximum)throw new InvalidDataException("Roslyn input exceeds size limit.");
        using var output=new MemoryStream();
        var buffer=new byte[8192];int count;
        while((count=await input.ReadAsync(buffer,ct))>0)
        {
            if(output.Length+count>maximum)throw new InvalidDataException("Roslyn input exceeds size limit.");
            output.Write(buffer,0,count);
        }
        return output.ToArray();
    }
    public static async Task<GraphSnapshot> EnrichAsync(GraphSnapshot graph,Repository repo,string manifest,CancellationToken ct=default)
    {
        if(graph.RepositoryId!=repo.Id)throw new InvalidDataException("Snapshot belongs to another repository.");
        var specification=await ReadBoundedAsync(manifest,1024*1024,ct);
        var projects=JsonSerializer.Deserialize<RoslynProject[]>(specification,new JsonSerializerOptions{PropertyNameCaseInsensitive=true})
            ??throw new InvalidDataException("Missing project manifest.");
        if(projects.Length is <1 or >100)throw new InvalidDataException("Supply 1–100 explicit projects.");
        using var identity=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        identity.AppendData(SHA256.HashData(specification));
        identity.AppendData(Encoding.UTF8.GetBytes(typeof(CSharpCompilation).Assembly.GetName().Version!.ToString()));
        var compilations=new Dictionary<string,CSharpCompilation>(StringComparer.Ordinal);
        var documents=graph.Documents.ToDictionary(d=>d.Path,StringComparer.Ordinal);
        var cachedReferences=new Dictionary<string,PortableExecutableReference>(StringComparer.Ordinal);
        long totalBytes=0,sourceBytes=0;int sourceCount=0;
        foreach(var project in projects)
        {
            ct.ThrowIfCancellationRequested();
            if(string.IsNullOrWhiteSpace(project.AssemblyName)||project.Sources is null||project.References is null
               ||project.Sources.Length is <1 or >10000||project.References.Length>500||compilations.ContainsKey(project.AssemblyName))
                throw new InvalidDataException("Invalid or duplicate Roslyn project.");
            if(!LanguageVersionFacts.TryParse(project.LanguageVersion,out var version))throw new InvalidDataException("Invalid C# language version.");
            var parse=new CSharpParseOptions(version,preprocessorSymbols:project.Defines??[]);
            var trees=new List<SyntaxTree>();
            foreach(var path in project.Sources.Distinct(StringComparer.Ordinal))
            {
                if(!path.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)||!documents.TryGetValue(path,out var doc))
                    throw new InvalidDataException("Roslyn source must occur in the imported C# snapshot.");
                var bytes=await ReadBoundedAsync(ScipImporter.SafeSourcePath(repo.Root,path),4*1024*1024,ct);
                if(!Convert.ToHexString(SHA256.HashData(bytes)).Equals(doc.Sha256,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Roslyn source differs from imported snapshot.");
                sourceBytes+=bytes.Length;sourceCount++;
                if(sourceBytes>128L*1024*1024||sourceCount>20000)throw new InvalidDataException("Roslyn aggregate source limit exceeded.");
                var text=new UTF8Encoding(false,true).GetString(bytes);
                // Current evidence API matches exact UTF-8 bytes; reject BOM rather than shift source positions.
                if(text.StartsWith('\uFEFF'))throw new InvalidDataException("Roslyn preview requires UTF-8 source without BOM.");
                trees.Add(CSharpSyntaxTree.ParseText(text,parse,path,cancellationToken:ct));
            }
            var references=new List<MetadataReference>();
            foreach(var reference in project.References.Distinct(StringComparer.Ordinal))
            {
                // Metadata is read only from explicit local paths. Never download or load assemblies for execution.
                if(!Path.IsPathFullyQualified(reference)||reference.StartsWith("//")||reference.StartsWith(@"\\")||!reference.EndsWith(".dll",StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Use fully qualified local DLL paths in the manifest.");
                if(!cachedReferences.TryGetValue(reference,out var metadata))
                {
                    var bytes=await ReadBoundedAsync(reference,64*1024*1024,ct);
                    totalBytes+=bytes.Length;
                    if(totalBytes>512L*1024*1024)throw new InvalidDataException("Roslyn reference limit exceeded.");
                    identity.AppendData(SHA256.HashData(bytes));
                    metadata=MetadataReference.CreateFromImage(ImmutableArray.CreateRange(bytes));
                    cachedReferences.Add(reference,metadata);
                }
                references.Add(metadata);
            }
            foreach(var name in project.ProjectReferences??[])
            {
                if(!compilations.TryGetValue(name,out var dependency))throw new InvalidDataException("Project references must precede dependents in the manifest.");
                references.Add(dependency.ToMetadataReference());
            }
            var compilation=CSharpCompilation.Create(project.AssemblyName,trees,references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,allowUnsafe:project.AllowUnsafe));
            graph=RoslynEnricher.AddCalls(graph,compilation,ct);
            compilations.Add(project.AssemblyName,compilation);
        }
        return graph with {Analyzer=graph.Analyzer+" manifest:"+Convert.ToHexString(identity.GetHashAndReset()).ToLowerInvariant()};
    }
}
