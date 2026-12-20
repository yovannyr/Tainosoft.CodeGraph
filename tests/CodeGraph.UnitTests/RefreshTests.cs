using CodeGraph.Domain;
namespace CodeGraph.UnitTests;
public sealed class RefreshTests
{
    [Fact]
    public void DetectsAddedModifiedDeletedAndRenameAsDeleteAdd()
    {
        var old=new WorktreeManifest("a","x",[new("A.cs","1"),new("B.cs","2"),new("C.cs","3")]);
        var next=new WorktreeManifest("b","y",[new("A.cs","4"),new("B.cs",null),new("D.cs","3")]);
        var diff=ManifestDiff.Compare(old,next);
        Assert.Equal(new[]{"D.cs"},diff.Added);
        Assert.Equal(new[]{"A.cs"},diff.Modified);
        Assert.Equal(new[]{"B.cs","C.cs"},diff.Deleted);
    }
}

public sealed class GitManifestTests
{
    [Fact]
    public async Task RealWorktreeCapturesChangesAndExcludesUntracked()
    {
        var temp=Path.GetTempPath();
        if(OperatingSystem.IsMacOS()&&temp.StartsWith("/var/"))temp="/private"+temp;
        var root=Path.Combine(temp,"tcg-manifest-"+Guid.NewGuid());
        Directory.CreateDirectory(root);
        try {
            async Task Git(params string[] args)
            {
                var info=new System.Diagnostics.ProcessStartInfo("git"){WorkingDirectory=root,UseShellExecute=false,RedirectStandardError=true,RedirectStandardOutput=true};
                foreach(var a in new[]{"-c","user.name=CodeGraph Test","-c","user.email=test@example.invalid","-c","commit.gpgsign=false","-c","core.hooksPath="+Path.Combine(root,"empty-hooks")}.Concat(args))info.ArgumentList.Add(a);
                using var process=System.Diagnostics.Process.Start(info)!;
                var error=process.StandardError.ReadToEndAsync();var output=process.StandardOutput.ReadToEndAsync();
                using var ct=new CancellationTokenSource(TimeSpan.FromSeconds(15));
                try{await process.WaitForExitAsync(ct.Token);}finally{if(!process.HasExited)process.Kill(entireProcessTree:true);}
                Assert.True(process.ExitCode==0,await error);await output;
            }
            Directory.CreateDirectory(Path.Combine(root,"empty-hooks"));
            await Git("init","-q");
            await File.WriteAllTextAsync(Path.Combine(root,"A.cs"),"class A {}");
            await File.WriteAllTextAsync(Path.Combine(root,"B.cs"),"class B {}");
            await File.WriteAllTextAsync(Path.Combine(root,"rust-toolchain"),"stable");
            await Git("add","A.cs","B.cs","rust-toolchain");
            await Git("commit","-qm","fixture");
            await File.WriteAllTextAsync(Path.Combine(root,"Untracked.cs"),"class Untracked {}");
            var first=await CodeGraph.Cli.WorktreeRefresh.CaptureAsync(root,default);
            Assert.Equal(3,first.Files.Count);
            await File.WriteAllTextAsync(Path.Combine(root,"A.cs"),"class A { int X; }");
            await File.WriteAllTextAsync(Path.Combine(root,"rust-toolchain"),"nightly");
            File.Move(Path.Combine(root,"B.cs"),Path.Combine(root,"C.cs"));
            await Git("add","-A");
            await Git("reset","--","Untracked.cs");
            var second=await CodeGraph.Cli.WorktreeRefresh.CaptureAsync(root,default);
            Assert.Equal(first.Commit,second.Commit);
            Assert.NotEqual(first.Fingerprint,second.Fingerprint);
            var diff=ManifestDiff.Compare(first,second);
            Assert.Equal(new[]{"C.cs"},diff.Added);
            Assert.Equal(new[]{"A.cs","rust-toolchain"},diff.Modified);
            Assert.Equal(new[]{"B.cs"},diff.Deleted);
            Assert.Equal(second.Fingerprint,(await CodeGraph.Cli.WorktreeRefresh.CaptureAsync(root,default)).Fingerprint);
        } finally {
            // Git object files can be read-only on Windows, even in a disposable fixture.
            if(OperatingSystem.IsWindows())
                foreach(var file in Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories))
                    File.SetAttributes(file,FileAttributes.Normal);
            Directory.Delete(root,true);
        }
    }
}
