namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Exercises capture traversal without executing Host code or opening native connections.</summary>
public sealed class GraphCaptureTraversalTests
{
    [Fact]
    public void ValidateCapture_GraphKeyMetadataAndExceptionFieldsInASnapshotClosure_TerminateWithoutCallbacks()
    {
        // Arrange
        var shape = GraphKey.Components(
            (CaptureKey value) => new
            {
                value.Tenant,
                value.Local,
            },
            parts => new CaptureKey(parts.Tenant, parts.Local));

        var probe = new CaptureProbe("ordinary");
        var comparer = new ValueComparer<long>(
            (left, right) => left == right,
            value => value.GetHashCode(),
            value => probe.Snapshot(value, shape));

        // Act
        var error = Record.Exception(() => GraphModelValidator.ValidateCapture(comparer.SnapshotExpression));

        // Assert
        Assert.Null(error);
        Assert.Equal(0, probe.GetterCalls);
        Assert.Equal(0, probe.CallbackCalls);
        Assert.Equal(0, probe.EqualityCalls);
        Assert.Equal(0, probe.HashCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ValidateCapture_DeepOrdinaryReferenceGraphs_TerminateWithOrWithoutACycle(
        bool cycle
    )
    {
        // Arrange
        var probe = new CaptureProbe("ordinary");
        var graph = Chain(probe, cycle);

        // Act
        var error = Record.Exception(() => GraphModelValidator.ValidateCapture(graph));

        // Assert
        Assert.Null(error);
        Assert.Equal(0, probe.GetterCalls);
        Assert.Equal(0, probe.CallbackCalls);
        Assert.Equal(0, probe.EqualityCalls);
        Assert.Equal(0, probe.HashCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ValidateCapture_AContextAtThe_EndOfADeepGraphIsRejectedWithoutADepthCutoff(
        bool cycle
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var graph = Chain(context, cycle);

        // Act
        var error = Record.Exception(() => GraphModelValidator.ValidateCapture(graph));

        // Assert
        Assert.Equal(
            GraphMappingFailureReason.ContextCapture,
            Assert.IsType<GraphMappingException>(error)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("reference")]
    [InlineData("boxed")]
    [InlineData("delegate")]
    [InlineData("multicast")]
    [InlineData("array")]
    [InlineData("struct-array")]
    public void ValidateCapture_ManagedContexts_RemainVisibleThroughReferenceAndValueCarriers(
        string carrier
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var hidden = new CaptureProbe(context);
        var ordinary = new CaptureProbe("ordinary");
        object captured = carrier switch
        {
            "reference" => new CaptureNode { Value = hidden },
            "boxed" => new CaptureValue(hidden),
            "delegate" => (Action)hidden.Callback,
            "multicast" => Delegate.Combine((Action)ordinary.Callback, (Action)hidden.Callback),
            "array" => new object?[,] { { ordinary, null }, { null, hidden } },
            _ => new[] { new CaptureValue(ordinary), new CaptureValue(hidden) },
        };

        // Act
        var error = Record.Exception(() => GraphModelValidator.ValidateCapture(captured));

        // Assert
        Assert.Equal(
            GraphMappingFailureReason.ContextCapture,
            Assert.IsType<GraphMappingException>(error)
                .Reason);

        Assert.Equal(0, hidden.GetterCalls);
        Assert.Equal(0, hidden.CallbackCalls);
        Assert.Equal(0, hidden.EqualityCalls);
        Assert.Equal(0, hidden.HashCalls);
        Assert.Equal(0, ordinary.GetterCalls);
        Assert.Equal(0, ordinary.CallbackCalls);
        Assert.Equal(0, ordinary.EqualityCalls);
        Assert.Equal(0, ordinary.HashCalls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void ValidateCapture_AnExceptionWithAHiddenManagedContext_DoesNotBypassCaptureValidation()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var captured = new InvalidOperationException("Captured exception state.")
        {
            Data = { ["hidden"] = context },
        };

        // Act
        var error = Record.Exception(() => GraphModelValidator.ValidateCapture(captured));

        // Assert
        Assert.Equal(
            GraphMappingFailureReason.ContextCapture,
            Assert.IsType<GraphMappingException>(error)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void ValidateCapture_WideMultidimensionalArrayCycles_PreserveLowerBoundsWithoutHostEqualityOrGetters()
    {
        // Arrange
        var probe = new CaptureProbe("ordinary");
        var captured = Array.CreateInstance(typeof(object), [128, 128], [-3, 7]);

        for (var first = -3; first < 125; first++)
        {
            for (var second = 7; second < 135; second++)
            {
                captured.SetValue(probe, first, second);
            }
        }

        captured.SetValue(captured, 124, 134);

        // Act
        var error = Record.Exception(() => GraphModelValidator.ValidateCapture(captured));

        // Assert
        Assert.Null(error);
        Assert.Equal(0, probe.GetterCalls);
        Assert.Equal(0, probe.CallbackCalls);
        Assert.Equal(0, probe.EqualityCalls);
        Assert.Equal(0, probe.HashCalls);
    }

    [Theory]
    [InlineData("context")]
    [InlineData("builder")]
    [InlineData("metadata")]
    [InlineData("services")]
    [InlineData("access")]
    public void ValidateCapture_ExistingForbiddenManagedCategories_StillRejectInsideNestedCaptures(
        string category
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        using var services = new ServiceCollection().BuildServiceProvider();
        var model = new ModelBuilder();
        object forbidden = category switch
        {
            "context" => context,
            "builder" => model,
            "metadata" => model.Model,
            "services" => services,
            _ => new BasicGraph(),
        };

        var captured = new CaptureValue(new object[] { new CaptureNode { Value = forbidden } });

        // Act
        var error = Record.Exception(() => GraphModelValidator.ValidateCapture(captured));

        // Assert
        Assert.Equal(
            GraphMappingFailureReason.ContextCapture,
            Assert.IsType<GraphMappingException>(error)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static CaptureNode Chain(
        object terminal,
        bool cycle
    )
    {
        var root = new CaptureNode();
        var last = root;

        for (var index = 0; index < 20_000; index++)
        {
            var next = new CaptureNode();
            last.Next = next;
            last = next;
        }

        last.Value = terminal;

        if (cycle)
        {
            last.Next = root;
        }

        return root;
    }

    private readonly record struct CaptureKey(
        long Tenant,
        long Local
    );

    // WHY: Graph's capture traversal reads this value through reflection; that read is under test.
    // ReSharper disable once NotAccessedPositionalProperty.Local
    private readonly record struct CaptureValue(object Value);

    private sealed class CaptureNode
    {
        // WHY: Graph's capture traversal reads these fields through reflection; that read is under test.
        // ReSharper disable once NotAccessedField.Local
        internal CaptureNode? Next;

        // WHY: Graph's capture traversal reads this field through reflection; that read is under test.
        // ReSharper disable once NotAccessedField.Local
        internal object? Value;
    }

    /// <summary>Hides its retained managed object in a base-class field rather than a readable property.</summary>
    private abstract class CaptureBase
    {
        private readonly object? _retained;

        protected CaptureBase(
            object? value
        )
        {
            _retained = value;
        }

        protected void KeepRetainedAlive() => GC.KeepAlive(_retained);
    }

    /// <summary>Fails if capture inspection calls any Host getter, delegate, comparer or snapshot callback.</summary>
    private sealed class CaptureProbe : CaptureBase
    {
        private readonly Exception _failure = new InvalidOperationException("Host capture callback executed.");

        public CaptureProbe(
            object? value
        )
            : base(value) { }

        internal int GetterCalls { get; private set; }
        internal int CallbackCalls { get; private set; }
        internal int EqualityCalls { get; private set; }
        internal int HashCalls { get; private set; }

        // WHY: The test asserts that Graph never reads this getter.
        // ReSharper disable once UnusedMember.Local
        internal object Value
        {
            get
            {
                GetterCalls++;

                throw _failure;
            }
        }

        internal void Callback()
        {
            CallbackCalls++;

            throw _failure;
        }

        internal long Snapshot(
            long original,
            object metadata
        )
        {
            CallbackCalls++;
            GC.KeepAlive(original);
            GC.KeepAlive(metadata);
            KeepRetainedAlive();

            throw _failure;
        }

        /// <inheritdoc />
        public override bool Equals(
            object? other
        )
        {
            EqualityCalls++;

            throw _failure;
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            // WHY: This fault-injection double records forbidden hashing before throwing; ordinary value hashing is
            // not implemented.
            // ReSharper disable once NonReadonlyMemberInGetHashCode
            HashCalls++;

            throw _failure;
        }
    }
}
