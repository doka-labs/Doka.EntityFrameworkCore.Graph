namespace Doka.Graph.Testing.Compilation;

/// <summary>Runs the fixed SDK compiler against the actual consuming test and product assemblies.</summary>
internal sealed partial class GraphCompilerDriver : IDisposable
{
    private readonly string _compiler;

    private readonly string _directory = Directory.CreateTempSubdirectory("doka-graph-acceptance-")
        .FullName;

    private readonly string _dotnetRoot;
    private readonly string[] _references;

    /// <summary>Resolves the fixed compiler, reference pack and this test build's real assemblies.</summary>
    internal GraphCompilerDriver()
    {
        _dotnetRoot = Environment.GetEnvironmentVariable("DOKA_GRAPH_TEST_DOTNET_ROOT")
            ?? Directory.GetParent(typeof(object).Assembly.Location)!.Parent!.Parent!.Parent!.FullName;

        _compiler = Path.Combine(_dotnetRoot, "sdk", "10.0.404", "Roslyn", "bincore", "csc.dll");
        var referencePack = Path.Combine(
            _dotnetRoot,
            "packs",
            "Microsoft.NETCore.App.Ref",
            "10.0.15",
            "ref",
            "net10.0");

        if (!File.Exists(_compiler)
            || !Directory.Exists(referencePack))
        {
            throw new InvalidOperationException(
                "Compiler acceptance requires SDK 10.0.404 and .NET 10.0.15 reference assemblies. "
                + "Set DOKA_GRAPH_TEST_DOTNET_ROOT to their installed SDK root.");
        }

        // WHY: These are the actual product and package assemblies from this test build. A copied API
        // declaration could make a negative compiler case pass while the shipped public API is broken.
        _references = Directory
            .GetFiles(referencePack, "*.dll")
            .Concat(
                Directory
                    .GetFiles(AppContext.BaseDirectory, "*.dll")
                    .Where(path => !Path
                            .GetFileName(path)
                            .StartsWith("System.", StringComparison.Ordinal)
                        && Path.GetFileName(path) != "netstandard.dll"
                        && Path.GetFileName(path) != "mscorlib.dll"))
            .Append(typeof(GraphAccess).Assembly.Location)
            .Append(typeof(GraphValue<>).Assembly.Location)
            .Append(typeof(MySqlDbContextOptionsBuilder).Assembly.Location)
            .Append(typeof(GraphCompilerDriver).Assembly.Location)
            .Distinct(StringComparer.Ordinal)
            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    public void Dispose() => Directory.Delete(_directory, true);

    /// <summary>Compiles owned temporary sources and preserves exact compiler diagnostics for assertions.</summary>
    /// <param name="sources">The owned temporary filenames and their source text.</param>
    /// <param name="additionalReferences">Additional assembly paths, or null to use only the qualified
    /// references.</param>
    /// <param name="assemblyName">The requested assembly identity, or null to generate a fresh name.</param>
    /// <param name="cancellationToken">Cancels source IO and compiler execution; owned process cleanup still
    /// completes.</param>
    /// <returns>The actual compiler exit code, diagnostics and output path.</returns>
    /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
    internal async Task<CompilationResult> CompileAsync(
        IReadOnlyDictionary<string, string> sources,
        IEnumerable<string>? additionalReferences,
        string? assemblyName,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var name = assemblyName
            ?? "GraphAcceptance_"
            + Guid
                .NewGuid()
                .ToString("N");

        var caseDirectory = Path.Combine(
            _directory,
            Guid
                .NewGuid()
                .ToString("N"));

        Directory.CreateDirectory(caseDirectory);
        var output = Path.Combine(caseDirectory, name + ".dll");
        var arguments = new List<string>
        {
            "-nologo",
            "-target:library",
            "-langversion:14.0",
            "-nullable:enable",
            "-deterministic+",
            "-out:" + Quote(output),
        };

        arguments.AddRange(
            _references
                .Concat(additionalReferences ?? [])
                .Distinct(StringComparer.Ordinal)
                .Select(path => "-reference:" + Quote(path)));

        foreach (var source in sources)
        {
            var path = Path.Combine(caseDirectory, name + "_" + Path.GetFileName(source.Key));
            await File.WriteAllTextAsync(
                path,
                source.Value,
                new UTF8Encoding(false),
                cancellationToken: cancellationToken
            );

            arguments.Add(Quote(path));
        }

        var response = Path.Combine(caseDirectory, name + ".rsp");
        await File.WriteAllLinesAsync(
            response,
            arguments,
            new UTF8Encoding(false),
            cancellationToken: cancellationToken
        );

        var executable = Path.Combine(
            _dotnetRoot,
            OperatingSystem.IsWindows()
                ? "dotnet.exe"
                : "dotnet");

        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = caseDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        start.ArgumentList.Add(_compiler);
        start.ArgumentList.Add("@" + response);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("The compiler did not start.");
        var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (Exception primary)
        {
            List<Exception>? cleanupFailures = null;

            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (Exception cleanup)
            {
                cleanupFailures = [cleanup];
            }

            try
            {
                // WHY: The compiler process owns files below this driver. Reap it before caller cleanup
                // removes those files; operation cancellation must not abandon the child process.
                await process.WaitForExitAsync(CancellationToken.None);
            }
            catch (Exception cleanup)
            {
                (cleanupFailures ??= []).Add(cleanup);
            }

            if (cleanupFailures is not null)
            {
                cleanupFailures.Insert(0, primary);

                throw new AggregateException("Compiler execution and owned process cleanup failed.", cleanupFailures);
            }

            throw;
        }

        var diagnostics = await stdout + await stderr;
        var codes = DiagnosticCodes()
            .Matches(diagnostics)
            .Select(match => match.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        return new CompilationResult(process.ExitCode, codes, diagnostics, output);
    }

    /// <summary>Reads a diagnostic fixture embedded by the consuming test assembly.</summary>
    internal static string CaseSource(
        string fileName
    )
    {
        var assembly = typeof(GraphCompilerDriver).Assembly;
        var resource = assembly
            .GetManifestResourceNames()
            .Single(name => name.EndsWith(
                fileName,
                StringComparison.Ordinal));

        using var stream = assembly.GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(stream);

        return reader.ReadToEnd();
    }

    private static string Quote(
        string value
    ) => "\"" + value.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    /// <summary>Extracts compiler error codes with one shared generated pattern.</summary>
    [GeneratedRegex(@"\berror (CS\d+)\b")]
    private static partial Regex DiagnosticCodes();
}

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
