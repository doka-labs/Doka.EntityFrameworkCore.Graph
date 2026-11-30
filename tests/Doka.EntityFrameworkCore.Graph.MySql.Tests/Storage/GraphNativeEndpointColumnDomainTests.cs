namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks protected endpoint comparison domains with source-preserving native operands.</summary>
public sealed class GraphNativeEndpointColumnDomainTests
{
    private static readonly bool[] s_expectedBoolTrueFalseTrue = [true, false, true];
    private readonly GraphDatabaseFixture _fixture;

    public GraphNativeEndpointColumnDomainTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Uses the accepted direct endpoint width and scale differences.</summary>
    public static TheoryData<string, string> Domains => Cases("varchar", "decimal");

    /// <summary>Requires every independently read native domain in a reversed relation.</summary>
    public static TheoryData<string, string> MissingDomains => Cases("source", "copied", "private");

    /// <summary>Compares complete raw values without narrowing to the opposite private field's capacity.</summary>
    [Theory]
    [MemberData(nameof(Domains))]
    public async Task InspectAsync_ReverseEndpointRelation_KeepsSourceFacetsAndNativeNonmatch(
        string target,
        string domain
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var relation = domain is "varchar"
            ? await ArrangeRelationAsync<GraphPrivateProofEndpointDomainTests.StringGraph>(
                resources,
                target,
                domain,
                "short",
                new string('x', 40),
                new string('x', 32),
                cancellationToken)
            : await ArrangeRelationAsync<GraphPrivateProofEndpointDomainTests.DecimalGraph>(
                resources,
                target,
                domain,
                1.12m,
                1.123m,
                1.12m,
                cancellationToken);

        using var observation = relation.Database.Probe.Observe();

        // Act
        var observed = await ReadReverseRelationAsync(relation, cancellationToken);

        // Assert
        AssertReverseRelation(relation, observed);
    }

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
            await MySqlGraphMutationScope.OpenAsync(
                definition,
                execution,
                boundary,
                cancellationToken));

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
            command => command.Sql.Contains(
                "__doka_matches",
                StringComparison.Ordinal));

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

    /// <summary>Cannot substitute another genuinely observed property for a required domain witness.</summary>
    [Theory]
    [MemberData(nameof(MissingDomains))]
    public async Task AcquireAsync_ReversedEndpointRelation_RequiresAllThreeActualObservedDomains(
        string target,
        string missing
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "varchar"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var definition = GraphBinding.Create(context, typeof(GraphPrivateProofEndpointDomainTests.StringGraph));
        var owner = definition.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Edge);
        var binding = GraphPrivateProofSchema.Bind(definition.Descriptor, owner);
        var from = owner.SourceKey!.Components.Single()
            .Property!.Metadata;

        var to = owner.TargetKey!.Components.Single()
            .Property!.Metadata;

        var (coordinate, use) = Coordinate(binding, owner.SourceKey);
        var other = Coordinate(binding, owner.TargetKey)
            .Coordinate;

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            definition,
            execution,
            boundary,
            cancellationToken);

        Exception? failure;
        using var observation = database.Probe.Observe();

        // Act
        using (var ownerRange = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            owner.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken))
        using (var privateRange = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            binding.Source.Metadata,
            new Dictionary<IProperty, object?> { [binding.Address[0]] = 7L },
            cancellationToken))
        using (var sourceColumns = await ReadSourceAsync(
            frame,
            definition,
            owner,
            ownerRange,
            [
                missing is "source"
                    ? from
                    : to,
            ],
            cancellationToken))
        using (var copiedColumns = await ReadSourceAsync(
            frame,
            definition,
            owner,
            ownerRange,
            [
                missing is "copied"
                    ? to
                    : from,
            ],
            cancellationToken))
        using (var privateColumns = await ReadPrivateAsync(
            frame,
            definition,
            binding,
            privateRange,
            [
                binding.Address[missing is "private"
                    ? other
                    : coordinate],
            ],
            cancellationToken))
        {
            failure = Record.Exception(() =>
            {
                using var relation = MySqlGraphNativeColumnFacts.Relation.ForReversedPrivateUse(

                    // WHY: Record.Exception completes this relation check inside all three observed-column ownership
                    // scopes.
                    // ReSharper disable once AccessToDisposedClosure
                    frame,
                    definition,
                    binding,
                    coordinate,
                    use,

                    // WHY: Record.Exception completes this relation check inside all three observed-column ownership
                    // scopes.
                    // ReSharper disable once AccessToDisposedClosure
                    sourceColumns,

                    // WHY: Record.Exception completes this relation check inside all three observed-column ownership
                    // scopes.
                    // ReSharper disable once AccessToDisposedClosure
                    copiedColumns,

                    // WHY: Record.Exception completes this relation check inside all three observed-column ownership
                    // scopes.
                    // ReSharper disable once AccessToDisposedClosure
                    privateColumns);
            });
        }

        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("An unobserved domain passed."),
            cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(3, database.Probe.Commands.Count(command => IsColumns(command.Sql)));
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.Contains(
                "__doka_matches",
                StringComparison.Ordinal));

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Same(host, context.Database.CurrentTransaction);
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

    private static async Task<NativeParameterObservation?> InsertAsync(
        NativeContext context,
        IEntityType metadata,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken,
        IProperty? observed = null
    )
    {
        var store = StoreObjectIdentifier.Table(metadata.GetTableName()!, metadata.GetSchema());
        var helper = context.GetService<ISqlGenerationHelper>();
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        List<string> columns = [];
        List<string> names = [];
        DbParameter? original = null;
        foreach (var (property, value) in values)
        {
            var name = $$"""@value{{names.Count.ToString(CultureInfo.InvariantCulture)}}""";
            columns.Add(helper.DelimitIdentifier(property.GetColumnName(store)!));
            names.Add(name);
            var parameter = property
                .GetRelationalTypeMapping()
                .CreateParameter(
                    command,
                    name,
                    value,
                    property.IsNullable);

            command.Parameters.Add(parameter);
            if (ReferenceEquals(property, observed))
            {
                original = parameter;
            }
        }

        command.CommandText = $$"""
            INSERT INTO {{helper.DelimitIdentifier(store.Name, store.Schema)}} ({{string.Join(',', columns)}})
            VALUES ({{string.Join(',', names)}})
            """;

        await command.PrepareAsync(cancellationToken);
        await command.ExecuteNonQueryAsync(cancellationToken);

        return original is null
            ? null
            : ObserveParameter(original);
    }

    private static NativeParameterObservation ObserveParameter(
        DbParameter parameter
    ) => new(
        parameter.ParameterName,
        parameter.DbType,
        Assert
            .IsType<MySqlParameter>(parameter)
            .MySqlDbType
            .ToString(),
        parameter.Size,
        parameter.Precision,
        parameter.Scale,
        parameter.Value);

    private static bool SameParameter(
        NativeParameterObservation original,
        NativeParameterObservation actual
    ) => original.DbType == actual.DbType
        && original.NativeType == actual.NativeType
        && original.Size == actual.Size
        && original.Precision == actual.Precision
        && original.Scale == actual.Scale
        && MySqlGraphNativeParameter.SameNativeValue(original.Value, actual.Value);

    private static async ValueTask<MySqlGraphNativeColumnFacts.ProtectedColumns> ReadSourceAsync(
        MySqlGraphMutationScope frame,
        GraphBinding definition,
        GraphSourceDescriptor source,
        MySqlGraphPhysicalSource.Range range,
        IReadOnlyList<IProperty> properties,
        CancellationToken cancellationToken
    )
    {
        using var observation = frame.BeginNativeScalarObservation(cancellationToken);

        return await MySqlGraphNativeColumnFacts
            .ReadProtectedAsync(
                frame,
                observation,
                definition,
                source,
                range.RequireLocator(frame, source.Metadata),
                properties,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static async ValueTask<MySqlGraphNativeColumnFacts.ProtectedColumns> ReadPrivateAsync(
        MySqlGraphMutationScope frame,
        GraphBinding definition,
        GraphPrivateProofSchema.Binding binding,
        MySqlGraphPhysicalSource.Range range,
        IReadOnlyList<IProperty> properties,
        CancellationToken cancellationToken
    )
    {
        using var observation = frame.BeginNativeMetadataObservation(
            range,
            binding.Source.Metadata,
            cancellationToken);

        return await MySqlGraphNativeColumnFacts
            .ReadProtectedAsync(
                frame,
                observation,
                definition,
                binding,
                range,
                properties,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static bool IsColumns(
        string sql
    ) => sql.Contains(
        "INNER JOIN information_schema.COLUMNS AS c",
        StringComparison.Ordinal);

    private static void Configure(
        ModelBuilder model,
        string domain
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        if (domain is "varchar")
        {
            model
                .Entity<GraphPrivateProofEndpointDomainTests.StringNode>()
                .ToTable("DomainStringNodes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<GraphPrivateProofEndpointDomainTests.StringNode>()
                .Property(row => row.Id)
                .HasMaxLength(128);

            model
                .Entity<GraphPrivateProofEndpointDomainTests.StringEdge>()
                .ToTable("DomainStringEdges")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<GraphPrivateProofEndpointDomainTests.StringEdge>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<GraphPrivateProofEndpointDomainTests.StringEdge>()
                .Property(row => row.From)
                .HasMaxLength(32)
                .IsRequired();

            model
                .Entity<GraphPrivateProofEndpointDomainTests.StringEdge>()
                .Property(row => row.To)
                .HasMaxLength(64)
                .IsRequired();

            model.HasGraph<GraphPrivateProofEndpointDomainTests.StringGraph>(graph =>
            {
                graph
                    .IsUndirected()
                    .FixedInstance(7L);

                graph.HostNodes<GraphPrivateProofEndpointDomainTests.StringNode>(node =>
                    node.HasNodeKey(row => row.Id));

                graph.Edges<GraphPrivateProofEndpointDomainTests.StringEdge>(edge =>
                    edge
                        .HasSource(row => row.From)
                        .HasTarget(row => row.To)
                        .WhereSource(row => row.Id > 0)
                        .PrivateProofs(proof => proof
                            .Version()
                            .ToTable("DomainStringProofs")));
            });
        }
        else
        {
            model
                .Entity<GraphPrivateProofEndpointDomainTests.DecimalNode>()
                .ToTable("DomainDecimalNodes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<GraphPrivateProofEndpointDomainTests.DecimalNode>()
                .Property(row => row.Id)
                .HasPrecision(10, 3)
                .ValueGeneratedNever();

            model
                .Entity<GraphPrivateProofEndpointDomainTests.DecimalEdge>()
                .ToTable("DomainDecimalEdges")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<GraphPrivateProofEndpointDomainTests.DecimalEdge>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<GraphPrivateProofEndpointDomainTests.DecimalEdge>()
                .Property(row => row.From)
                .HasPrecision(10, 2);

            model
                .Entity<GraphPrivateProofEndpointDomainTests.DecimalEdge>()
                .Property(row => row.To)
                .HasPrecision(10, 3);

            model.HasGraph<GraphPrivateProofEndpointDomainTests.DecimalGraph>(graph =>
            {
                graph
                    .IsUndirected()
                    .FixedInstance(7L);

                graph.HostNodes<GraphPrivateProofEndpointDomainTests.DecimalNode>(node =>
                    node.HasNodeKey(row => row.Id));

                graph.Edges<GraphPrivateProofEndpointDomainTests.DecimalEdge>(edge =>
                    edge
                        .HasSource(row => row.From)
                        .HasTarget(row => row.To)
                        .WhereSource(row => row.Id > 0)
                        .PrivateProofs(proof => proof
                            .Version()
                            .ToTable("DomainDecimalProofs")));
            });
        }
    }

    // WHY: Mapped column values carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Holds one arranged endpoint relation, its seeded rows and the native frame it reads through.</summary>
    private sealed record EndpointRelation(
        string Domain,
        NativeDatabase Database,
        NativeContext Context,
        GraphBinding Definition,
        GraphSourceDescriptor Owner,
        GraphPrivateProofSchema.Binding Binding,
        IProperty From,
        IProperty To,
        int FromCoordinate,
        int FromUse,
        int ToCoordinate,
        int ToUse,
        IProperty StoredFrom,
        IProperty StoredTo,
        Dictionary<IProperty, object?> ForwardValues,
        NativeParameterObservation OriginalTo,
        IDbContextTransaction Host,
        GraphExecutionScope Execution,
        MySqlGraphMutationBoundary Boundary,
        MySqlGraphMutationScope Frame,
        object First,
        object Second,
        object Narrowed
    );

    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    /// <summary>Holds what one native endpoint relation read observed.</summary>
    private sealed record ReverseRelationObservation(
        bool[] Matches,
        int Rows,
        object? InverseValue,
        int? InverseSize,
        int? InverseScale,
        NativeParameterObservation? InverseParameter,
        bool TrailingRow
    );
}
