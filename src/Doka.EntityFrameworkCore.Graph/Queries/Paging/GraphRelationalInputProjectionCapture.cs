namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes logical scalar cells using the actual finalized native projection ordinals.</summary>
internal sealed record GraphRelationalInputProjectionLayout(
    int[] Ordinals,
    string[] StoreTypes
)
{
    /// <summary>Gets whether off-page native projections can be evaluated without extra domain failures.</summary>
    internal bool TotalNativeProjection { get; init; }

    /// <summary>Gets whether native scalar values have a proved stable evaluation shape.</summary>
    internal bool StableNativeValues { get; init; }

    /// <summary>Gets whether the translated native evaluation has a proved repeatable scalar shape.</summary>
    internal bool RepeatableNativeEvaluation { get; init; }

    /// <summary>Gets actual finalized SQL aliases for exact native result-basis copying.</summary>
    internal string[] PhysicalAliases { get; init; } = [];

    /// <summary>Gets actual SQL scalar mappings, including typed getters and value converters.</summary>
    internal RelationalTypeMapping[] Mappings { get; init; } = [];

    /// <summary>Gets whether the original native SELECT already matches the complete logical transport.</summary>
    internal bool IsIdentity
    {
        get
        {
            if (Ordinals.Length != StoreTypes.Length)
            {
                return false;
            }

            // WHY: Compare each stored ordinal with its position and stop at the first nonidentity mapping.
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var index = 0; index < Ordinals.Length; index++)
            {
                if (Ordinals[index] != index)
                {
                    return false;
                }
            }

            return true;
        }
    }
}

/// <summary>Receives the cached compiler's immutable layout during synchronous native command preparation.</summary>
internal sealed class GraphRelationalInputProjectionCapture : IDisposable
{
    // WHY: EF Core's cached query compiler publishes the layout during command preparation without a Graph parameter;
    // the capture follows the current Host command's asynchronous flow and is never retained in the compiled query.
    private static readonly AsyncLocal<GraphRelationalInputProjectionCapture?> s_current = new();
    private readonly GraphRelationalInputProjectionCapture? _previous;
    private DbContext? _context;
    private bool _disposed;

    private GraphRelationalInputProjectionLayout? _layout;

    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    private IReadOnlyDictionary<string, object?>? _parameters;

    /// <summary>Scopes publication to the actual Host command without retaining it in compiled queries.</summary>
    internal GraphRelationalInputProjectionCapture(
        DbContext context
    )
    {
        _context = context;
        _previous = s_current.Value;
        s_current.Value = this;
    }

    /// <summary>Inspects actual execution inputs after all runtime parameter factories have completed.</summary>
    /// <remarks>The publisher's own bookkeeping value is not a source-eligibility input.</remarks>
    internal bool HasRuntimeInputs
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var parameters = _parameters ?? throw Invalid();

            // WHY: QueryContext retains input keys after SQL processing can remove native parameter bindings.
            // Check those keys directly for the first nonpublication input after shaper bindings exist.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var name in parameters.Keys)
            {
                if (!StringComparer.Ordinal.Equals(name, GraphRelationalInputProjection.PublicationParameter))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        s_current.Value = _previous;
        _layout = null;
        _parameters = null;
        _context = null;
    }

    /// <summary>Publishes immutable native compiler facts on execution, including compiled-query cache hits.</summary>
    internal static bool Publish(
        QueryContext context,
        GraphRelationalInputProjectionLayout layout
    )
    {
        var capture = s_current.Value;

        if (capture is null
            || capture._disposed
            || !ReferenceEquals(capture._context, context.Context)
            || capture._layout is not null)
        {
            throw Invalid();
        }

        capture._layout = layout;
        capture._parameters = context.Parameters;

        return true;
    }

    /// <summary>Requires a publication from the actual native compilation/execution pipeline.</summary>
    internal GraphRelationalInputProjectionLayout Require(
        int cellCount
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_layout is not { } layout
            || layout.Ordinals.Length != cellCount)
        {
            throw Invalid();
        }

        return layout;
    }

    private static GraphQueryException Invalid() => new(
        GraphQueryFailureReason.QualificationUndetermined,
        "Native input preparation did not publish its exact Host-bound scalar projection layout.");
}
