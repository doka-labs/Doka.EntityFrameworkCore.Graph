using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Doka.EntityFrameworkCore.Graph.Postgres;

/// <summary>Transports UTC graph instants through PostgreSQL timezone-free columns with unchanged ticks.</summary>
internal sealed class PostgresGraphTimestampModelConvention
    : IModelFinalizingConvention
{
    private static readonly ValueConverter<DateTime, DateTime> s_nativeClock = new(
        value => DateTime.SpecifyKind(value, DateTimeKind.Unspecified),
        value => DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private readonly IRelationalTypeMappingSource _mappings;

    public PostgresGraphTimestampModelConvention(
        IRelationalTypeMappingSource mappings
    )
    {
        _mappings = mappings;
    }

    /// <inheritdoc />
    public void ProcessModelFinalizing(
        IConventionModelBuilder builder,
        IConventionContext<IConventionModelBuilder> context
    )
    {
        var model = builder.Metadata;
        var definitions = GraphModelCompiler.Bind(model, GraphDeclarationStore.Get((IMutableModel)model));
        var properties = definitions
            .SelectMany(GraphRelationalModelPolicy.TimeProperties)
            .Distinct();

        foreach (var property in properties)
        {
            var mapping = _mappings.FindMapping((IProperty)property)
                ?? throw new GraphMappingException(
                    GraphMappingFailureReason.NativeFacetUnsupported,
                    "A PostgreSQL graph instant lost its selected native mapping.");

            if ((mapping.Converter?.ProviderClrType ?? mapping.ClrType) != typeof(DateTime)
                || !IsWithoutTimeZone(mapping))
            {
                continue;
            }

            // WHY: Npgsql requires Unspecified for timestamp, while Graph instants are UTC. Compose
            // after the Host write codec and before its read codec; neither conversion changes ticks.
            // Keep Host converter metadata and all non-Graph fields intact, including ordinary clocks.
            var converter = mapping.Converter?.ComposeWith(s_nativeClock) ?? s_nativeClock;
            ((IMutableProperty)property).SetTypeMapping(mapping.Clone(converter: converter));
        }
    }

    private static bool IsWithoutTimeZone(
        RelationalTypeMapping mapping
    ) =>
        StringComparer.OrdinalIgnoreCase.Equals(mapping.StoreTypeNameBase, "timestamp without time zone")
        || (StringComparer.OrdinalIgnoreCase.Equals(mapping.StoreTypeNameBase, "timestamp")
            && !mapping.StoreType.EndsWith("with time zone", StringComparison.OrdinalIgnoreCase));
}
