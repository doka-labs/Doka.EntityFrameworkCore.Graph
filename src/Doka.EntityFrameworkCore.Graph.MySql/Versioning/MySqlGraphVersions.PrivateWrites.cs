namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphVersions
{
    // WHY: Address operands carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Binds fresh opaque stamps and the insert or update; null SQL when no component must change.</summary>
    private static (IReadOnlyList<object?> Selected, List<MySqlGraphParameter> Parameters,
        Dictionary<IProperty, Guid> Stamps, string? Sql) PrivateWrite(
            GraphPrivateProofSchema.Binding binding,
            MySqlGraphMutationTable table,
            MySqlGraphPhysicalSource.PointGroup point,
            MySqlGraphPhysicalSource.Page? existing,
            bool initialize
        )
    {
        var selected = existing is null
            ? point.Forward
            : binding
                .Address
                .Select(property => (object?)existing.ReadProviderOperand(0, property))
                .ToArray();

        var parameters = PointParameters(binding, selected);
        var stamps = new Dictionary<IProperty, Guid>();
        List<string> values = [];
        List<string> columns = [];
        for (var index = 0; index < binding.Components.Count; index++)
        {
            var property = binding.Components[index];
            if (!initialize
                && property.Name != "PrivateVersion")
            {
                continue;
            }

            var name = "proofStamp" + index.ToString(CultureInfo.InvariantCulture);
            var stamp = Guid.NewGuid();
            stamps.Add(property, stamp);
            parameters.Add(new MySqlGraphParameter(name, property.GetRelationalTypeMapping(), stamp, false));
            columns.Add(table.Column(property));
            values.Add($$"""@{{name}}""");
        }

        if (!initialize
            && values.Count == 0)
        {
            return (selected, parameters, stamps, null);
        }

        var predicates = binding.Address.Select((property, index) => $$"""
            {{table.Column(property)}} = @proofAddress{{
                index.ToString(CultureInfo.InvariantCulture)
            }}
            """);

        var sql = initialize
            ? $$"""
            INSERT INTO {{table.Address}} ({{
                string.Join(", ", binding.Address.Select(property => table.Column(property)))
            }}, {{string.Join(", ", columns)}}) VALUES ({{
                string.Join(
                    ", ",
                    parameters
                        .Take(binding.Address.Count)
                        .Select(parameter => $$"""@{{parameter.Name}}"""))
            }},
             {{string.Join(", ", values)}})
            """
            : $$"""
            UPDATE {{table.Address}} SET {{
                string.Join(
                    ", ",
                    columns.Zip(
                        values,
                        (column, value) => $$"""{{column}} = {{value}}"""))
            }} WHERE {{string.Join(" AND ", predicates)}}
            """;

        return (selected, parameters, stamps, sql);
    }

    private static void RequireStamps(
        MySqlGraphPhysicalSource.Page observed,
        Dictionary<IProperty, Guid> stamps
    )
    {
        foreach (var (property, stamp) in stamps)
        {
            if (observed.Value(0, property) is not Guid actual
                || actual != stamp)
            {
                throw Invalid("The actual private proof readback does not contain the supplied opaque stamp.");
            }
        }
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static async Task WritePrivateAsync(
        MySqlGraphWriteProtection protection,
        GraphPrivateProofSchema.Binding binding,
        MySqlGraphMutationTable table,
        MySqlGraphPhysicalSource.PointGroup point,
        MySqlGraphPhysicalSource.Page? existing,
        bool initialize,
        CancellationToken cancellationToken
    )
    {
        var (selected, parameters, stamps, sql) = PrivateWrite(binding, table, point, existing, initialize);

        if (sql is null)
        {
            return;
        }

        protection.BeforePrivateProofEffect();
        var affected = await MySqlGraphCommand
            .ExecuteAsync(
                protection.Frame.Lease,
                protection.Frame.Execution,
                sql,
                parameters,
                cancellationToken)
            .ConfigureAwait(false);

        if (affected != 1)
        {
            throw Invalid("The actual private proof write did not affect exactly one owner.");
        }

        using var scope = protection.BorrowVersionScope();
        using var stored = scope.OpenProofSource(binding);
        using var observed = await stored
            .ReadGroupsAsync(
                [new MySqlGraphPhysicalSource.PointGroup(selected)],
                cancellationToken)
            .ConfigureAwait(false);

        if (observed is not { Count: 1 })
        {
            throw Invalid("The actual written private proof did not produce one current native owner.");
        }

        RequireStamps(observed, stamps);
    }

    private static async Task DeletePrivateAsync(
        MySqlGraphWriteProtection protection,
        GraphPrivateProofSchema.Binding binding,
        MySqlGraphMutationTable table,
        MySqlGraphPhysicalSource.PointGroup point,
        CancellationToken cancellationToken
    )
    {
        var parameters = PointParameters(binding, point.Forward);
        var match = string.Join(
            " AND ",
            binding.Address.Select((property, index) => $$"""
                {{table.Column(property)}} = @proofAddress{{
                    index.ToString(CultureInfo.InvariantCulture)
                }}
                """));

        protection.BeforePrivateProofEffect();
        var affected = await MySqlGraphCommand
            .ExecuteAsync(
                protection.Frame.Lease,
                protection.Frame.Execution,
                $$"""DELETE FROM {{table.Address}} WHERE {{match}}""",
                parameters,
                cancellationToken)
            .ConfigureAwait(false);

        if (affected != 1)
        {
            throw Invalid("The actual private proof retirement did not remove exactly one owner.");
        }

        using var scope = protection.BorrowVersionScope();
        using var stored = scope.OpenProofSource(binding);
        using var observed = await stored
            .ReadGroupsAsync([point], cancellationToken)
            .ConfigureAwait(false);

        if (observed is not null)
        {
            throw Invalid("The retired private proof remains present under its protected native address.");
        }
    }
}
