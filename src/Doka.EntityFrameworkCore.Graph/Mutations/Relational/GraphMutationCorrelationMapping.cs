namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns lossless private correlation transport independently of Host property facets.</summary>
internal static class GraphMutationCorrelationMapping
{
    internal static bool Supports(
        DbContext context,
        Type type
    ) => type != typeof(decimal)
        || context.Database.ProviderName != "Microsoft.EntityFrameworkCore.SqlServer";

    internal static RelationalTypeMapping Resolve(
        DbContext context,
        Type type
    )
    {
        if (!Supports(context, type))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "The native provider cannot preserve the complete CLR decimal correlation domain.");
        }

        var mapping = context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(type)
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "Database-projected correlation requires an actual native scalar mapping.");

        if (type != typeof(decimal)
            || mapping.StoreTypeNameBase.Equals("TEXT", StringComparison.OrdinalIgnoreCase))
        {
            return mapping;
        }

        if (context.Database.ProviderName == "Npgsql.EntityFrameworkCore.PostgreSQL")
        {
            // WHY: Unconstrained numeric preserves each input's original scale. Forcing scale28
            // onto a 29-digit integral value changes its wire representation and can make an
            // otherwise representable decimal unreadable by the provider's native decimal reader.
            return mapping.WithStoreTypeAndSize("numeric", null);
        }

        // WHY: Host defaults such as decimal(18,2) are intentionally narrower than caller
        // correlation. A CLR decimal can need 29 integral or 28 fractional digits; this private
        // common domain preserves both without modifying any Host column or property mapping.
        return mapping
            .WithPrecisionAndScale(57, 28)
            .WithStoreTypeAndSize($"{mapping.StoreTypeNameBase}(57,28)", mapping.Size);
    }
}
