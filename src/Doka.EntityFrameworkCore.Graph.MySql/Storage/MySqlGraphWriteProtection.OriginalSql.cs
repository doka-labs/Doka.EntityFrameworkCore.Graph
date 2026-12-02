namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Binds stored-original native SQL and orientations without changing captured comparison domains.</summary>
internal sealed partial class MySqlGraphWriteProtection
{
    /// <summary>
    /// Derives orientations from captured original values without requiring participating endpoint nodes.
    /// </summary>
    internal ValueTask<(EdgeKind Kind, GraphArcSet Arcs)> ReadStoredOriginalArcsAsync(
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        CancellationToken cancellationToken
    ) => ReadStoredOriginalArcsCoreAsync(source, root, row, null, cancellationToken);

    // WHY: Original row cells carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Binds the locked structural read of one stored original through its page or bound root.</summary>
    private string StoredArcSql(
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        CurrentPage? page,
        MySqlGraphMutationScope.NativeObservation? processing,
        List<MySqlGraphParameter> parameters
    )
    {
        var stored = page is null
            ? BindStoredOriginalSql(source, root, row, parameters)
            : BindStoredOriginalSql(
                page,
                row,
                parameters,
                processing
                ?? throw Invariant("The native original read lost its actual scalar loan."));

        var structure = BindStoredStructure(source, root, row, stored, parameters);
        return $$"""
            SELECT {{structure.Self}}, {{structure.Directed}}, {{structure.Undirected}}
             FROM {{string.Join(" CROSS JOIN ", stored.Tables)}} WHERE
             {{string.Join(" AND ", stored.Predicates)}} LOCK IN SHARE MODE
            """;
    }

    private static EdgeKind StoredKind(
        DbDataReader reader,
        out bool self
    )
    {
        self = reader.GetBoolean(0);
        var isDirected = reader.GetBoolean(1);
        var isUndirected = reader.GetBoolean(2);

        if (isDirected == isUndirected)
        {
            throw Invariant("The captured original has no unique declared native structural kind.");
        }

        return isDirected
            ? EdgeKind.Directed
            : EdgeKind.Undirected;
    }

    private Exception? ReleaseArcRead(
        MySqlGraphMutationScope.NativeObservation? processing,
        bool reserved,
        Exception? failure
    )
    {
        if (processing is { } observation)
        {
            try
            {
                observation.Dispose();
            }
            catch (Exception secondary)
            {
                failure = MySqlGraphMutationCleanup.Append(_boundary, failure, secondary);
            }
        }

        if (reserved)
        {
            failure = MySqlGraphMutationCleanup.Release(_boundary, Frame.Execution, 1, failure);
        }

        return failure;
    }

    private async ValueTask<(EdgeKind Kind, GraphArcSet Arcs)> ReadStoredOriginalArcsCoreAsync(
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        CurrentPage? page,
        CancellationToken cancellationToken
    )
    {
        RelationalDataReader? reader = null;
        MySqlGraphNativeReadDependency.RowInputs? inputs = null;
        MySqlGraphMutationScope.NativeObservation? processing = null;
        Exception? failure = null;
        var reserved = false;
        var self = false;
        var actualKind = default(EdgeKind);

        try
        {
            if (page is not null)
            {
                processing = Frame.BeginNativeScalarObservation(cancellationToken);
                inputs = page.NativeInputs(row);
            }

            List<MySqlGraphParameter> parameters = [];
            var sql = StoredArcSql(source, root, row, page, processing, parameters);

            Frame.Execution.Retain(1);
            reserved = true;
            RequireNative(inputs, processing, cancellationToken);
            reader = await MySqlGraphCommand
                .ReadAsync(
                    Frame.Lease,
                    Frame.Execution,
                    sql,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            RequireNative(inputs, processing, cancellationToken);
            var found = await reader
                .DbDataReader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false);

            RequireNative(inputs, processing, cancellationToken);

            if (!found)
            {
                throw Invariant("The protected original lost an actual physical endpoint witness.");
            }

            Frame.Execution.AcquireTransition();
            actualKind = StoredKind(reader.DbDataReader, out self);

            var duplicate = await reader
                .DbDataReader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false);

            RequireNative(inputs, processing, cancellationToken);

            if (duplicate)
            {
                Frame.Execution.AcquireTransition();

                throw Invariant("The captured original endpoint tuple resolves to multiple physical principals.");
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(_boundary, reader, failure)
            .ConfigureAwait(false);

        try
        {
            RequireNative(inputs, processing, CancellationToken.None);
        }
        catch (Exception secondary)
        {
            failure = MySqlGraphMutationCleanup.Append(_boundary, failure, secondary);
        }

        failure = ReleaseArcRead(processing, reserved, failure);
        GraphReadCleanup.Throw(failure);
        Validate();

        return (actualKind, GraphArcSet.Create(Descriptor.Rules, actualKind, self));
    }

    private void RequireNative(
        MySqlGraphNativeReadDependency.RowInputs? inputs,
        MySqlGraphMutationScope.NativeObservation? processing,
        CancellationToken cancellationToken
    )
    {
        if (inputs is not null)
        {
            var scalarObservation = processing
                ?? throw Invariant("The native original read lost its actual scalar loan.");

            scalarObservation.RequireScalarCurrent(Frame, cancellationToken);
            inputs.RequireCurrent(Frame, Descriptor);
        }
    }

    /// <summary>Shares captured native kind and self predicates without reinterpreting mapped role constants.</summary>
    internal (string Self, string Directed, string Undirected) BindStoredStructure(
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        StoredOriginalSql stored,
        List<MySqlGraphParameter> parameters
    )
    {
        var equality = new string[stored.From.Count];

        for (var index = 0; index < equality.Length; index++)
        {
            equality[index] = $$"""({{stored.From[index]}} <=> {{stored.To[index]}})""";
        }

        var table = stored.OriginalTable;
        var directed = Descriptor.Kind is GraphKind.Undirected
            ? "0"
            : "1";

        var undirected = Descriptor.Kind is GraphKind.Undirected
            ? "1"
            : "0";

        if (source.EdgeKind is { } kindProperty)
        {
            var mapping = kindProperty.Metadata.GetRelationalTypeMapping();
            var captured = "kind" + parameters.Count.ToString(CultureInfo.InvariantCulture);
            parameters.Add(new MySqlGraphParameter(captured, mapping, root.Value(row, kindProperty.Metadata), false));

            // WHY: CASE inherits the actual column's native comparison type and collation while
            // comparing the captured BEFORE value. Reading the current payload instead would lose
            // the old structural kind during an explicitly coordinated Host participation change.
            var native = $$"""
                (CASE WHEN 0 THEN {{
                    table.Column(kindProperty.Metadata, "original")
                }} ELSE @{{captured}} END)
                """;

            directed = Kind(EdgeKind.Directed);
            undirected = Kind(EdgeKind.Undirected);

            string Kind(
                EdgeKind kind
            )
            {
                var constant = MySqlGraphOriginalIdentity.KindConstant(source, kind);

                var name = "kind" + parameters.Count.ToString(CultureInfo.InvariantCulture);
                parameters.Add(new MySqlGraphParameter(name, mapping, constant.Value, false));

                return $$"""({{native}} <=> @{{name}})""";
            }
        }

        return ($$"""({{string.Join(" AND ", equality)}})""", directed, undirected);
    }

    /// <summary>Binds captured original values and native principal joins for both orientation consumers.</summary>
    internal StoredOriginalSql BindStoredOriginalSql(
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        List<MySqlGraphParameter> parameters
    ) => BindStoredOriginalSqlCore(source, root, row, parameters, null);

    /// <summary>Binds the complete native PK of one actual page row under its caller's scalar loan.</summary>
    internal StoredOriginalSql BindStoredOriginalSql(
        CurrentPage page,
        object?[] row,
        List<MySqlGraphParameter> parameters,
        MySqlGraphMutationScope.NativeObservation observation
    )
    {
        observation.RequireScalarCurrent(Frame, Frame.Execution.CancellationToken);
        var inputs = page.NativeInputs(row);
        inputs.RequireCurrent(Frame, Descriptor);

        return BindStoredOriginalSqlCore(page.Source, page.Root, row, parameters, inputs);
    }

    private StoredOriginalSql BindStoredOriginalSqlCore(
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        List<MySqlGraphParameter> parameters,
        MySqlGraphNativeReadDependency.RowInputs? inputs
    )
    {
        Validate();
        root.ValidateOwner(Frame, source, GraphKey, this);

        if (source.Kind is not GraphSourceKind.Edge
            || Descriptor.Sources.All(candidate => !ReferenceEquals(candidate, source)))
        {
            throw new InvalidOperationException("Stored SQL requires this frame's actual original source.");
        }

        return new StoredOriginalBinder(
                this,
                SourceWitnesses.ModelTable(source.Metadata),
                root,
                row,
                parameters,
                inputs)
            .Bind(source);
    }

    /// <summary>Renders a captured or literal canonical value with its existing native mapping and collation.</summary>
    private string StoredParameter(
        GraphKeyComponentDescriptor component,
        object? value,
        List<MySqlGraphParameter> parameters,
        string? nativeColumn = null
    )
    {
        var mapping = MySqlGraphProjection.NativeMapping(
            component,
            _binding.Context.GetService<IRelationalTypeMappingSource>());

        var name = "endpoint" + parameters.Count.ToString(CultureInfo.InvariantCulture);
        parameters.Add(new MySqlGraphParameter(name, mapping, value, false));

        if (nativeColumn is not null)
        {
            // WHY: Captured BEFORE values retain the actual column's comparison domain. Plain
            // parameters instead inherit the connection collation, which can disagree on PAD
            // aliases and turn one native self edge into two orientations. The column supplies
            // type/collation only; its current payload must not replace the captured value.
            return $$"""(CASE WHEN 0 THEN {{nativeColumn}} ELSE @{{name}} END)""";
        }

        return $$"""
            @{{name}}{{
                (component.NativeValue is { ProviderClrType: var provider, Collation: { } collation }
                    && provider == typeof(string)
                        ? $$""" COLLATE {{Quote(collation)}}"""
                        : string.Empty)
            }}
            """;
    }
}
