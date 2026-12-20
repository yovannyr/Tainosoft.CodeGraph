# Optional C# semantic call enrichment

The standard SCIP importer does not infer calls from references.
For an explicitly approved compilation, supply a JSON file to the CLI:
```sh
dotnet run --project src/CodeGraph.Cli -- sync --repo UUID --scip index.scip --roslyn-manifest /trusted/local/project-compilations.json
```

The manifest is an array of projects in dependency order. Example shapes
(the reference DLL paths are placeholders; replace with the actual reference
assemblies for the precise build target, not arbitrary DLLs):

```json
[
  {
    "assemblyName": "Fixture.Core",
    "sources": ["Core/Calculator.cs"],
    "references": ["/absolute/path/to/reference/System.Runtime.dll"],
    "languageVersion": "latest",
    "defines": ["DEBUG"]
  },
  {
    "assemblyName": "Fixture.Consumer",
    "sources": ["Consumer/Feature.cs"],
    "references": ["/absolute/path/to/reference/System.Runtime.dll"],
    "projectReferences": ["Fixture.Core"],
    "languageVersion": "latest",
    "defines": ["DEBUG"]
  }
]
```

Supply all source files and reference assemblies that the actual compilation
requires, including exact conditional symbols. Paths in sources are relative
to the registered worktree and must be present in the imported SCIP snapshot.
DLL paths must be fully qualified local files. The manifest is trusted
operator input; do not use a generated or downloaded manifest without review.

No MSBuild, project scripts, source generators, analyzers or assembly execution.
The CLR metadata is read into memory (512 MiB aggregate reference limit, 128 MiB aggregate source limit). Compilation errors, missing dependencies,
invalid source hashes or BOM input are rejected without publishing a snapshot.
The manifest and reference hashes participate in the analyzer identity;
changing the enrichment inputs causes a new snapshot even when the SCIP
bytes and worktree are unchanged.

Each CALLS edge requires a Roslyn-resolved method invocation and exact
unambiguous matching SCIP occurrences for its method declaration and reference.
This records static targets, not runtime dispatch. Project configuration must
match the compiler that produced SCIP; matching file hashes alone does not
prove this. Unsupported cases include generated source, delegate calls,
lambdas/local functions, constructors, accessors, dynamic and reflection.
No complete call graph or coverage is claimed. Use the existing MCP tools
get_callers and get_callees to inspect explicit call evidence.

The fixture uses independent compiler-derived SCIP, not external scip-dotnet.
Full .NET project auto-discovery and external toolchain compatibility remain
open. No external indexer is run by this preview.

Compiler-proven method overrides and explicit/implicit interface implementations
are also added as OVERRIDES and IMPLEMENTS where both declaration positions map
to exact source-hash-verified SCIP keys. External declarations without source
evidence remain unlinked.
