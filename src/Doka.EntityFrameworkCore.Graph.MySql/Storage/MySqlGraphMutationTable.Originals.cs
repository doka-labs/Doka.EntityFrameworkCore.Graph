namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphMutationTable
{
    /// <summary>Requires the actual declared original FK of this exclusively owned derived table.</summary>
    internal GraphAdjacencyOriginalDescriptor RequireOriginalWitness(
        MySqlGraphWriteProtection.CurrentPage page,
        object?[] row
    )
    {
        page.RequireRow(page.Owner, row);
        var protection = page.Owner.Protection;
        var adjacency = protection.Descriptor.Adjacency
            ?? throw Invariant("An original copy requires its actual adjacency definition.");

        if (page.Source.Kind is not GraphSourceKind.Edge)
        {
            throw Invariant("A derived original requires its actual admitted edge source page.");
        }

        var role = adjacency.Tables.SingleOrDefault(table => table.EntityName == Metadata.Name);

        if (role?.Role is not (GraphAdjacencyTableRole.MultiOwner
            or GraphAdjacencyTableRole.SimpleArc
            or GraphAdjacencyTableRole.CompactOriginal))
        {
            throw Invariant("Only the actual derived original owner can copy its original witness.");
        }

        var decoder = adjacency.Originals.Single(original => original.SourcePaths.Contains(page.Source.Path));
        var sourceTable = StoreObjectIdentifier.Create(page.Source.Metadata, StoreObjectType.Table)
            ?? throw Invariant("The current original has no actual physical table.");

        var witness = decoder
            .WitnessTuple
            .Select(property => property.Metadata)
            .ToArray();

        var principal = decoder
            .ScopedPrincipalTuple
            .Select(property => property.Metadata)
            .ToArray();

        if (!decoder.PrincipalTable.Equals(sourceTable)
            || witness.Length == 0
            || witness.Length != principal.Length
            || witness.Any(property => !Properties.Contains(property))
            || principal.Any(property => property.GetColumnName(sourceTable) is null)
            || Metadata
                .GetForeignKeys()
                .All(key => !(key.Properties.SequenceEqual(witness)
                    && key.PrincipalKey.Properties.SequenceEqual(principal))))
        {
            throw Invariant("The derived witness lost its exact declared physical original FK.");
        }

        return decoder;
    }

    /// <summary>
    /// Copies one rebuild original without roundtripping its physical witness through model values.
    /// </summary>
    internal async ValueTask<int> InsertRebuildOriginalAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        ulong generation,
        MySqlGraphWriteProtection.CurrentPage page,
        object?[] row,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken
    )
    {
        scope.RequireRebuildGeneration(generation);
        page.RequireRow(scope, row);
        MySqlGraphWriterSourceQuery.ValidatePhysicalShape(Metadata);
        var protection = scope.Protection;
        var frame = protection.Frame;
        MySqlGraphMutationScope.NativeObservation? processing = null;
        MySqlGraphNativeReadDependency.RowInputs? inputs = null;
        List<MySqlGraphParameter> parameters = [];
        string? sql = null;
        Exception? failure = null;

        try
        {
            processing = frame.BeginNativeScalarObservation(cancellationToken);
            inputs = page.NativeInputs(row);
            sql = RebuildCopySql(page, row, values, inputs, parameters);

            processing.Value.RequireScalarCurrent(frame, cancellationToken);
            inputs.RequireCurrent(frame, protection.Descriptor);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        if (processing is { } observation)
        {
            try
            {
                observation.Dispose();
            }
            catch (Exception cleanup)
            {
                failure = MySqlGraphMutationCleanup.Append(frame.Boundary, failure, cleanup);
            }
        }

        GraphReadCleanup.Throw(failure);
        var actualInputs = inputs ?? throw Invariant("The rebuild copy lost its actual native source inputs.");
        var statement = sql ?? throw Invariant("The rebuild copy lost its generated native statement.");
        actualInputs.RequireCurrent(frame, protection.Descriptor);
        scope.RequireRebuildGeneration(generation);
        protection.BeforeEffect();
        var affected = await MySqlGraphCommand
            .ExecuteWorkspaceAsync(
                frame,
                statement,
                parameters,
                actualInputs.Dependency,
                Completed,
                cancellationToken)
            .ConfigureAwait(false);

        actualInputs.RequireCurrent(frame, protection.Descriptor);
        scope.RequireRebuildGeneration(generation);

        return affected;

        void Completed(
            int count
        )
        {
            actualInputs.RequireCurrent(frame, protection.Descriptor);

            if (count != 1)
            {
                throw Invariant("The native rebuild copy did not insert exactly one protected original witness.");
            }
        }
    }

    // WHY: Mapped column values carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Renders the copy of one original row, taking witness columns from the source row itself.</summary>
    private string RebuildCopySql(
        MySqlGraphWriteProtection.CurrentPage page,
        object?[] row,
        IReadOnlyDictionary<IProperty, object?> values,
        MySqlGraphNativeReadDependency.RowInputs inputs,
        List<MySqlGraphParameter> parameters
    )
    {
        var decoder = RequireOriginalWitness(page, row);
        var source = new MySqlGraphMutationTable(page.Source.Metadata, _sql);
        var primary = page.Source.Metadata.FindPrimaryKey()
                ?.Properties
            ?? throw Invariant("A rebuild copy requires its actual complete source primary key.");

        var copied = new Dictionary<IProperty, IProperty>(ReferenceEqualityComparer.Instance);

        for (var index = 0; index < decoder.WitnessTuple.Count; index++)
        {
            copied.Add(decoder.WitnessTuple[index].Metadata, decoder.ScopedPrincipalTuple[index].Metadata);
        }

        var selected = values
            .Keys
            .Concat(copied.Keys)
            .Distinct()
            .ToArray();

        var columns = new string[selected.Length];
        var payload = new string[selected.Length];

        for (var index = 0; index < selected.Length; index++)
        {
            var property = selected[index];

            if (!Properties.Contains(property))
            {
                throw Invariant("A rebuild copy requires actual columns of its selected derived owner.");
            }

            columns[index] = Column(property);

            if (copied.TryGetValue(property, out var origin))
            {
                payload[index] = source.Column(origin, "original");
            }
            else
            {
                var name = "copy" + parameters.Count.ToString(CultureInfo.InvariantCulture);
                parameters.Add(
                    new MySqlGraphParameter(
                        name,
                        property.GetRelationalTypeMapping(),
                        values[property],
                        property.IsNullable));

                payload[index] = $$"""@{{name}}""";
            }
        }

        var uses = primary
            .Select((property, index) => (index, property))
            .ToArray();

        var predicate = MySqlGraphSourceQuery.NativeInputPredicate(source, "original", inputs, uses, parameters);
        return $$"""
            INSERT INTO {{Address}} ({{string.Join(", ", columns)}}) SELECT {{string.Join(", ", payload)}}
             FROM {{source.Address}} AS `original` WHERE {{predicate}}
            """;
    }
}
