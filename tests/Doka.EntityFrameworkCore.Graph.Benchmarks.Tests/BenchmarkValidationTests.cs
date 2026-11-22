namespace Doka.EntityFrameworkCore.Graph.Benchmarks.Tests;

/// <summary>Guards the real BDN declarations before expensive generated-process smoke execution.</summary>
public sealed class BenchmarkValidationTests
{
    /// <summary>Gets every actual class, including future declarations that need smoke qualification.</summary>
    public static TheoryData<Type> Workloads => BenchmarkWorkloads.Cases();

    /// <summary>
    /// The retained comparison and consumer inventory includes all seventeen actual workload classes.
    /// </summary>
    [Fact]
    public void BenchmarkValidation_Inventory_IncludesEveryRetainedWorkload()
    {
        // Arrange
        var assembly = typeof(Program).Assembly;

        // Act
        var workloads = BenchmarkWorkloads.Types;

        // Assert
        Assert.Equal(17, workloads.Count);
        Assert.All(workloads, type => Assert.Same(assembly, type.Assembly));
    }

    /// <summary>Actual classes are unsealed and pass structural BDN validators with one paired baseline per
    /// group.</summary>
    /// <param name="type">The actual executable workload declaration.</param>
    [Theory]
    [MemberData(nameof(Workloads))]
    public void Where_Workloads_HaveValidSameInputReferenceGroups(
        Type type
    )
    {
        // Arrange
        using var discovery = BenchmarkConverter.TypeToBenchmarks(type, BenchmarkSmokeSelection.Configuration());
        var validation = new ValidationParameters(discovery.BenchmarksCases, discovery.Config);

        // Act
        // WHY: Rider can build Debug for these cheap structure checks. Real measurement configuration
        // retains its optimization validator; explicit Dry execution is qualified from Release binaries.
        var errors = discovery
            .Config
            .GetValidators()
            .Where(validator => validator is not JitOptimizationsValidator)
            .SelectMany(validator => validator.Validate(validation))
            .Where(error => error.IsCritical)
            .ToArray();

        var cases = discovery.BenchmarksCases.ToImmutableArray();
        var groups = cases
            .GroupBy(item => discovery.Config.Orderer.GetLogicalGroupKey(cases, item))
            .ToArray();

        // Assert
        Assert.False(type.IsSealed);
        Assert.Empty(errors);
        Assert.NotEmpty(cases);
        Assert.All(cases, item => Assert.NotEmpty(item.Descriptor.Categories));

        if (typeof(NativeBenchmarkCase).IsAssignableFrom(type))
        {
            Assert.All(
                cases,
                item => Assert.Equal(
                    item.Descriptor.Baseline
                        ? nameof(NativeBenchmarkCase.SetupReferenceAsync)
                        : nameof(NativeBenchmarkCase.SetupCandidateAsync),
                    item.Descriptor.GlobalSetupMethod?.Name));
        }

        var group = Assert.Single(groups);
        Assert.Single(group, item => item.Descriptor.Baseline);
        Assert.Equal(
            type == typeof(ScimBenchmarks)
                ? 1
                : 2,
            group.Count());
    }

    /// <summary>The configuration guard rejects the exact sealed-declaration failure before generated
    /// execution.</summary>
    [Fact]
    public void SelectMany_StructuralValidation_RejectsSealedWorkloads()
    {
        // Arrange
        using var discovery = BenchmarkConverter.TypeToBenchmarks(typeof(SealedValidationFixture));
        var validation = new ValidationParameters(discovery.BenchmarksCases, discovery.Config);

        // Act
        var errors = discovery
            .Config
            .GetValidators()
            .OfType<CompilationValidator>()
            .SelectMany(validator => validator.Validate(validation))
            .ToArray();

        // Assert
        Assert.Contains(
            errors,
            error => error.IsCritical
                && error.Message.Contains("sealed", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Actual jobs retain build optimization validation; structural checks do not weaken
    /// measurements.</summary>
    [Fact]
    public void OfType_MeasurementConfiguration_RetainsOptimizationValidation()
    {
        // Arrange
        using var discovery = BenchmarkConverter.TypeToBenchmarks(typeof(CoreWeightedBenchmarks));

        // Act
        var validators = discovery
            .Config
            .GetValidators()
            .OfType<JitOptimizationsValidator>()
            .ToArray();

        // Assert
        Assert.True(
            Assert.Single(validators)
                .TreatsWarningsAsErrors);

        Assert.False(discovery.Config.Options.HasFlag(ConfigOptions.DisableOptimizationsValidator));
    }

    /// <summary>Provides deliberately invalid declaration metadata exclusively for the validator regression.</summary>
    public sealed class SealedValidationFixture
    {
        /// <summary>Gets or sets an instance input so the fixture contains no stateless fake performance
        /// claim.</summary>
        public int Value { get; set; } = 1;

        /// <summary>Exists only to trigger the real sealed-type validator; it is never measured.</summary>
        [Benchmark]
        public int Read() => Value;
    }
}
