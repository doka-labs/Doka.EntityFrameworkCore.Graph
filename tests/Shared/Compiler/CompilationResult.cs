namespace Doka.Graph.Testing.Compilation;

/// <summary>Retains one real compiler outcome and the owned assembly path until driver disposal.</summary>
internal sealed record CompilationResult(
    int ExitCode,
    string[] DiagnosticCodes,
    string Output,
    string AssemblyPath
)
{
    internal Assembly Load(
        AssemblyLoadContext? context = null
    )
    {
        Assert.True(ExitCode == 0, Output);

        return (context ?? AssemblyLoadContext.Default)
            .LoadFromAssemblyPath(AssemblyPath);
    }
}
