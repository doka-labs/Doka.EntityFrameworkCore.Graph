namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeEndpointColumnDomainTests
{
    /// <summary>Uses the accepted direct endpoint width and scale differences.</summary>
    public static TheoryData<string, string> Domains => Cases("varchar", "decimal");

    /// <summary>Requires every independently read native domain in a reversed relation.</summary>
    public static TheoryData<string, string> MissingDomains => Cases("source", "copied", "private");

    // WHY: Mapped column values carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
    // object.
    private async Task<EndpointRelation> ArrangeRelationAsync<TGraph>(
        GraphTestResources resources,
        string target,
        string domain,
        object first,
        object second,
        object narrowed,
        CancellationToken cancellationToken
    )
        where TGraph : GraphAccess
    {
        var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, domain),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        resources.Own(database);
        var context = resources.Own(database.CreateContext());
        var definition = GraphBinding.Create(context, typeof(TGraph));
        var owner = definition.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Edge);
        var binding = GraphPrivateProofSchema.Bind(definition.Descriptor, owner);
        var from = owner.SourceKey!.Components.Single()
            .Property!.Metadata;

        var to = owner.TargetKey!.Components.Single()
            .Property!.Metadata;

        var (fromCoordinate, fromUse) = Coordinate(binding, owner.SourceKey);
        var (toCoordinate, toUse) = Coordinate(binding, owner.TargetKey);
        var storedFrom = binding.Address[fromCoordinate];
        var storedTo = binding.Address[toCoordinate];
        var forwardValues = ProofValues(binding, owner, storedFrom, storedTo, first, second);
        var originalTo = await SeedAsync(
            context,
            owner,
            binding,
            forwardValues,
            ProofValues(binding, owner, storedFrom, storedTo, narrowed, first),
            from,
            to,
            first,
            second,
            cancellationToken);

        var host = resources.Own(await context.Database.BeginTransactionAsync(cancellationToken));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        var frame = resources.Own(
            await MySqlGraphMutationScope.OpenAsync(definition, execution, boundary, cancellationToken));

        return new EndpointRelation(
            domain,
            database,
            context,
            definition,
            owner,
            binding,
            from,
            to,
            fromCoordinate,
            fromUse,
            toCoordinate,
            toUse,
            storedFrom,
            storedTo,
            forwardValues,
            originalTo,
            host,
            execution,
            boundary,
            frame,
            first,
            second,
            narrowed);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Reads the forward, reversed and control points through one native endpoint relation.</summary>
    private static async Task<ReverseRelationObservation> ReadReverseRelationAsync(
        EndpointRelation relation,
        CancellationToken cancellationToken
    )
    {
        bool[] matches = [false, false, false];
        int rows;
        object? inverseValue;
        int? inverseSize;
        int? inverseScale;
        NativeParameterObservation? inverseParameter;
        bool trailingRow;

        using (var ownerRange = await MySqlGraphPhysicalSource.AcquireAsync(
            relation.Frame,
            relation.Owner.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken))
        using (var privateRange = await MySqlGraphPhysicalSource.AcquireAsync(
            relation.Frame,
            relation.Binding.Source.Metadata,
            new Dictionary<IProperty, object?> { [relation.Binding.Address[0]] = 7L },
            cancellationToken))
        using (var sourceColumns = await ReadSourceAsync(
            relation.Frame,
            relation.Definition,
            relation.Owner,
            ownerRange,
            [relation.From, relation.To],
            cancellationToken))
        using (var privateColumns = await ReadPrivateAsync(
            relation.Frame,
            relation.Definition,
            relation.Binding,
            privateRange,
            relation.Binding.Address,
            cancellationToken))
        using (var forwardFrom = MySqlGraphNativeColumnFacts.Relation.ForPrivateUse(
            relation.Frame,
            relation.Definition,
            relation.Binding,
            relation.FromCoordinate,
            relation.FromUse,
            sourceColumns,
            privateColumns))
        using (var forwardTo = MySqlGraphNativeColumnFacts.Relation.ForPrivateUse(
            relation.Frame,
            relation.Definition,
            relation.Binding,
            relation.ToCoordinate,
            relation.ToUse,
            sourceColumns,
            privateColumns))
        using (var reverseFrom = MySqlGraphNativeColumnFacts.Relation.ForReversedPrivateUse(
            relation.Frame,
            relation.Definition,
            relation.Binding,
            relation.FromCoordinate,
            relation.FromUse,
            sourceColumns,
            sourceColumns,
            privateColumns))
        using (var reverseTo = MySqlGraphNativeColumnFacts.Relation.ForReversedPrivateUse(
            relation.Frame,
            relation.Definition,
            relation.Binding,
            relation.ToCoordinate,
            relation.ToUse,
            sourceColumns,
            sourceColumns,
            privateColumns))
        using (var inverse = reverseFrom.Reverse())
        using (var cursor = ownerRange.OpenCursor([relation.From, relation.To]))
        using (var source = await cursor.ReadAsync(1, cancellationToken)
            ?? throw new InvalidOperationException("The actual endpoint source row is absent."))
        {
            var rawFrom = source.ReadProviderOperand(0, relation.From);
            var rawTo = source.ReadProviderOperand(0, relation.To);
            await using var inverseCommand = relation
                .Context
                .Database
                .GetDbConnection()
                .CreateCommand();

            var input = rawTo
                .Relate(relation.Frame, reverseFrom)
                .Relate(relation.Frame, inverse)
                .Parameter(relation.To, "inverse");

            var restored = MySqlGraphCommand.BindNativeParameter(inverseCommand, input);
            inverseValue = restored.Value;
            inverseSize = input.Mapping.Size;
            inverseScale = input.Mapping.Scale;
            inverseParameter = ObserveParameter(restored);
            using var page = await privateRange.ReadGroupsAsync(
                    relation.Binding.Address,
                    [
                        new MySqlGraphPhysicalSource.PointGroup(
                            Tuple(
                                rawFrom.Relate(relation.Frame, forwardFrom),
                                rawTo.Relate(relation.Frame, forwardTo))),
                        new MySqlGraphPhysicalSource.PointGroup(
                            Tuple(
                                rawTo.Relate(relation.Frame, reverseFrom),
                                rawFrom.Relate(relation.Frame, reverseTo))),
                        new MySqlGraphPhysicalSource.PointGroup(Tuple(relation.Narrowed, relation.First)),
                    ],
                    cancellationToken)
                ?? throw new InvalidOperationException("The genuine forward/control private rows are absent.");

            rows = page.Count;

            for (var row = 0; row < page.Count; row++)
            {
                for (var group = 0; group < matches.Length; group++)
                {
                    matches[group] |= page.Matches(row, group);
                }
            }

            using var trailingPage = await cursor.ReadAsync(1, cancellationToken);
            trailingRow = trailingPage is not null;

            object?[] Tuple(
                object a,
                object b
            ) => relation.Binding.Source.Metadata.FindPrimaryKey()!
                .Properties
                .Select(property => true switch
                {
                    _ when ReferenceEquals(property, relation.StoredFrom) => a,
                    _ when ReferenceEquals(property, relation.StoredTo) => b,
                    _ => relation.ForwardValues[property],
                })

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();
        }

        await relation.Frame.CompleteAsync(cancellationToken);

        return new ReverseRelationObservation(
            matches,
            rows,
            inverseValue,
            inverseSize,
            inverseScale,
            inverseParameter,
            trailingRow);
    }

    private static void AssertReverseRelation(
        EndpointRelation relation,
        ReverseRelationObservation observed
    )
    {
        Assert.False(observed.TrailingRow);
        Assert.Equal(s_expectedBoolTrueFalseTrue, observed.Matches);
        Assert.Equal(2, observed.Rows);
        Assert.Equal(relation.Second, observed.InverseValue);
        Assert.True(
            SameParameter(relation.OriginalTo, Assert.IsType<NativeParameterObservation>(observed.InverseParameter)));

        if (relation.Domain is "varchar")
        {
            Assert.Equal(64, observed.InverseSize);
        }
        else
        {
            Assert.Equal(3, observed.InverseScale);
        }

        Assert.Empty(relation.Owner.Metadata.GetForeignKeys());
        Assert.DoesNotContain(
            relation.Binding.Origins.SelectMany(coordinate => coordinate.Uses),
            origin => origin is GraphPrivateProofSchema.ForeignKeyOrigin);

        Assert.Equal(2, relation.Database.Probe.Commands.Count(command => IsColumns(command.Sql)));
        var point = Assert.Single(
            relation.Database.Probe.Commands,
            command => command.Sql.Contains("__doka_matches", StringComparison.Ordinal));

        Assert.Contains(point.Parameters, parameter => SameParameter(relation.OriginalTo, parameter));
        Assert.All(relation.Database.Probe.Commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Equal(0L, relation.Execution.RetainedRecords);
        Assert.Equal(0, relation.Database.Probe.OpenReaders);
        Assert.Equal(0, relation.Database.Probe.HostConstructions);
        Assert.Equal(0, relation.Database.Probe.HostMaterializations);
        Assert.False(relation.Boundary.EffectsMayHaveDispatched);
        Assert.Empty(relation.Boundary.CleanupFailures);
        Assert.Same(relation.Host, relation.Context.Database.CurrentTransaction);
    }

    private static TheoryData<string, string> Cases(
        params string[] modes
    )
    {
        var cases = new TheoryData<string, string>();
        var selectedTargets = MariaDbTarget.Selected();

        // WHY: Preserve catalog order when generating each selected native target's test cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
        {
            var target = selectedTargets[targetIndex];
            foreach (var mode in modes)
            {
                cases.Add(target.Alias, mode);
            }
        }

        return cases;
    }

    private static (int Coordinate, int Use) Coordinate(
        GraphPrivateProofSchema.Binding binding,
        GraphKeyDescriptor key
    )
    {
        for (var coordinate = 0; coordinate < binding.Origins.Count; coordinate++)
        {
            var uses = binding.Origins[coordinate].Uses;
            for (var use = 0; use < uses.Count; use++)
            {
                if (uses[use] is GraphPrivateProofSchema.EndpointOrigin endpoint
                    && ReferenceEquals(endpoint.Key, key))
                {
                    return (coordinate, use);
                }
            }
        }

        throw new InvalidOperationException("The canonical direct endpoint use is absent.");
    }

    private static Dictionary<IProperty, object?> ProofValues(
        GraphPrivateProofSchema.Binding binding,
        GraphSourceDescriptor owner,
        IProperty from,
        IProperty to,
        object first,
        object second
    )
    {
        var values = new Dictionary<IProperty, object?>
        {
            [binding.Source.GraphKey!.Components.Single()
                .Property!.Metadata] = 7L,
            [from] = first,
            [to] = second,
        };

        if (owner.Key is { } key)
        {
            foreach (var component in key.Components.Where(component => component.Literal is not null))
            {
                values[binding.Source.Key!.Components[component.Index].Property!.Metadata] = component.Literal!.Value;
            }
        }

        var indexedComponents = binding.Components;

        // WHY: Fill each declared endpoint proof component without changing the binding tuple.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var componentIndex = 0; componentIndex < indexedComponents.Count; componentIndex++)
        {
            var component = indexedComponents[componentIndex];
            values[component] = Guid.Empty;
        }

        return values;
    }

    private static async Task<NativeParameterObservation> SeedAsync(
        NativeContext context,
        GraphSourceDescriptor owner,
        GraphPrivateProofSchema.Binding binding,
        IReadOnlyDictionary<IProperty, object?> forward,
        IReadOnlyDictionary<IProperty, object?> control,
        IProperty from,
        IProperty to,
        object first,
        object second,
        CancellationToken cancellationToken
    )
    {
        await context.Database.OpenConnectionAsync(cancellationToken);
        var originalTo = await InsertAsync(
                context,
                owner.Metadata,
                new Dictionary<IProperty, object?>
                {
                    [owner.Metadata.FindPrimaryKey()!.Properties.Single()] = 1,
                    [from] = first,
                    [to] = second,
                },
                cancellationToken,
                to)
            ?? throw new InvalidOperationException("The actual original source parameter was not bound.");

        await InsertAsync(context, binding.Source.Metadata, forward, cancellationToken);
        await InsertAsync(context, binding.Source.Metadata, control, cancellationToken);

        return originalTo;
    }
}
