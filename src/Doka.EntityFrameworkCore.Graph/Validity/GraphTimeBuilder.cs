namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes optional input conversion and explicit precision policy for one temporal graph mapping.</summary>
/// <remarks>Records typed model declarations. Finalization qualifies them against the completed host model.</remarks>
[PublicAPI]
public sealed class GraphTimeBuilder
{
    private readonly GraphTimeDeclaration _declaration;

    internal GraphTimeBuilder(
        GraphTimeDeclaration declaration
    )
    {
        _declaration = declaration;
    }

    /// <summary>
    /// Assigns optional temporal input conversion for this mapping, without replacing EF's stored-value conversion.
    /// </summary>
    /// <param name="converter">
    /// Optional graph input conversion for this temporal mapping, separate from EF stored-value conversion.
    /// </param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphTimeBuilder UseInputConverter(
        ValueConverter<DateTime, DateTime> converter
    )
    {
        ArgumentNullException.ThrowIfNull(converter);

        if (_declaration.InputConverter is not null)
        {
            throw new InvalidOperationException("A graph time policy cannot select two different converter forms.");
        }

        _declaration.ValueConverter = GraphDeclarationMerge.Select(
            _declaration.ValueConverter,
            converter,
            "Time.InputConverter");

        return this;
    }

    /// <summary>
    /// Assigns optional temporal input conversion for this mapping, without replacing EF's stored-value conversion.
    /// </summary>
    /// <param name="converter">
    /// Optional graph input conversion for this temporal mapping, separate from EF stored-value conversion.
    /// </param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphTimeBuilder UseInputConverter(
        Func<DateTime, DateTime> converter
    )
    {
        ArgumentNullException.ThrowIfNull(converter);

        if (_declaration.ValueConverter is not null)
        {
            throw new InvalidOperationException("A graph time policy cannot select two different converter forms.");
        }

        _declaration.InputConverter = GraphDeclarationMerge.Select(
            _declaration.InputConverter,
            converter,
            "Time.InputConverter");

        return this;
    }

    /// <summary>
    /// Explicitly requests rejection of finer input precision instead of the normal compatible normalization policy.
    /// </summary>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphTimeBuilder RejectPrecisionLoss()
    {
        _declaration.RejectPrecisionLoss = true;

        return this;
    }
}

/// <summary>Retains input interpretation and precision-loss policy for binding to shared time rules.</summary>
internal sealed class GraphTimeDeclaration
{
    internal ValueConverter<DateTime, DateTime>? ValueConverter { get; set; }
    internal Func<DateTime, DateTime>? InputConverter { get; set; }
    internal bool RejectPrecisionLoss { get; set; }
    internal GraphTimeDeclaration Clone() => (GraphTimeDeclaration)MemberwiseClone();
}
