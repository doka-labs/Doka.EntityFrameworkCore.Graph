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

        var sdkVersion = BuildMetadata("DokaCompilerSdkVersion");
        var referencePackVersion = BuildMetadata("DokaCompilerReferencePackVersion");
        _compiler = Path.Combine(_dotnetRoot, "sdk", sdkVersion, "Roslyn", "bincore", "csc.dll");
        var referencePack = Path.Combine(
            _dotnetRoot,
            "packs",
            "Microsoft.NETCore.App.Ref",
            referencePackVersion,
            "ref",
            "net10.0");

        if (!File.Exists(_compiler)
            || !Directory.Exists(referencePack))
        {
            throw new InvalidOperationException(
                $"Compiler acceptance requires SDK {sdkVersion} and .NET {referencePackVersion} reference "
                + "assemblies. Set DOKA_GRAPH_TEST_DOTNET_ROOT to their installed SDK root.");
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

    // WHY: The compiler and reference pack are those of the SDK that global.json pins and that built this test
    // application. Versions written here drifted from global.json and failed once a runner image dropped the older
    // SDK.
    private static string BuildMetadata(
        string key
    ) => typeof(GraphCompilerDriver)
            .Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .SingleOrDefault(attribute => attribute.Key == key)
            ?.Value
        ?? throw new InvalidOperationException($"The test build did not record {key}.");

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
        var arguments = CompilerArguments(output, additionalReferences);

        foreach (var source in sources)
        {
            var path = Path.Combine(caseDirectory, name + "_" + Path.GetFileName(source.Key));
            await File.WriteAllTextAsync(
                path,
                source.Value,
                new UTF8Encoding(false),
                cancellationToken: cancellationToken);

            arguments.Add(Quote(path));
        }

        var response = Path.Combine(caseDirectory, name + ".rsp");
        await File.WriteAllLinesAsync(
            response,
            arguments,
            new UTF8Encoding(false),
            cancellationToken: cancellationToken);

        var start = CompilerStart(caseDirectory, response);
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
        var codes = DistinctDiagnosticCodes(diagnostics);

        return new CompilationResult(process.ExitCode, codes, diagnostics, output);
    }

    private List<string> CompilerArguments(
        string output,
        IEnumerable<string>? additionalReferences
    )
    {
        List<string> arguments =
        [
            "-nologo",
            "-target:library",
            "-langversion:14.0",
            "-nullable:enable",
            "-deterministic+",
            "-out:" + Quote(output),
            .. _references
                .Concat(additionalReferences ?? [])
                .Distinct(StringComparer.Ordinal)
                .Select(path => "-reference:" + Quote(path)),
        ];

        return arguments;
    }

    private ProcessStartInfo CompilerStart(
        string caseDirectory,
        string response
    )
    {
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

        return start;
    }

    private static string[] DistinctDiagnosticCodes(
        string diagnostics
    ) => DiagnosticCodes()
        .Matches(diagnostics)
        .Select(match => match.Groups[1].Value)
        .Distinct(StringComparer.Ordinal)
        .Order(StringComparer.Ordinal)
        .ToArray();

    /// <summary>Reads a diagnostic fixture embedded by the consuming test assembly.</summary>
    internal static string CaseSource(
        string fileName
    )
    {
        var assembly = typeof(GraphCompilerDriver).Assembly;
        var resource = assembly
            .GetManifestResourceNames()
            .Single(name => name.EndsWith(fileName, StringComparison.Ordinal));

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
