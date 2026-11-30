namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Observes accepted direct endpoint domains without treating read equality as write capacity.</summary>
public sealed class GraphPrivateProofEndpointDomainTests
{
    private readonly GraphDatabaseFixture _servers;

    public GraphPrivateProofEndpointDomainTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }

    /// <summary>Pairs actual native profiles with distinct accepted width and decimal-scale domains.</summary>
    public static TheoryData<string, string> Cases
    {
        get
        {
            var result = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias, "varchar");
                result.Add(target.Alias, "decimal");
            }

            return result;
        }
    }

    /// <summary>Preserves full source values when a reverse point cannot fit the opposite stored field.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task InspectAsync_DirectUEndpointNativeEquality_PreservesObservedSourceFacets(
        string target,
        string domain
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var endpoint = domain is "varchar"
            ? await ArrangeEndpointAsync<StringGraph>(
                resources,
                target,
                ConfigureString,
                "short",
                new string('x', 40),
                new string('x', 32),
                cancellationToken)
            : await ArrangeEndpointAsync<DecimalGraph>(
                resources,
                target,
                ConfigureDecimal,
                1.12m,
                1.123m,
                1.12m,
                cancellationToken);

        // Act
        var forward = await CountAsync(
            endpoint.Context,
            endpoint.Binding,
            endpoint.ForwardValues,
            endpoint.From,
            endpoint.First,
            endpoint.To,
            endpoint.Second,
            endpoint.StoredFrom,
            endpoint.StoredTo,
            cancellationToken);

        var reverse = await CountAsync(
            endpoint.Context,
            endpoint.Binding,
            endpoint.ForwardValues,
            endpoint.To,
            endpoint.Second,
            endpoint.From,
            endpoint.First,
            endpoint.StoredFrom,
            endpoint.StoredTo,
            cancellationToken);

        var control = await CountAsync(
            endpoint.Context,
            endpoint.Binding,
            endpoint.ForwardValues,
            endpoint.From,
            endpoint.NarrowedControl,
            endpoint.From,
            endpoint.First,
            endpoint.StoredFrom,
            endpoint.StoredTo,
            cancellationToken);

        // Assert
        AssertEndpointCounts(endpoint, forward, reverse, control);
    }

    // WHY: Mapped column values carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
    // object.
    private async Task<Endpoint> ArrangeEndpointAsync<TGraph>(
        GraphTestResources resources,
        string target,
        Action<ModelBuilder> configure,
        object first,
        object second,
        object narrowedControl,
        CancellationToken cancellationToken
    )
        where TGraph : GraphAccess
    {
        var database = await _servers.CreateDatabaseAsync(
            target,
            configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        resources.Own(database);
        var context = resources.Own(database.CreateContext());
        await context.Database.OpenConnectionAsync(cancellationToken);
        var definition = GraphBinding.Create(context, typeof(TGraph))
            .Descriptor;

        var source = definition.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var node = definition.Sources.Single(candidate => candidate.Kind is GraphSourceKind.HostNode);
        var binding = GraphPrivateProofSchema.Bind(definition, source);
        var from = source.SourceKey!.Components.Single()
            .Property!.Metadata;

        var to = source.TargetKey!.Components.Single()
            .Property!.Metadata;

        var storedFrom = binding.Source.SourceKey!.Components.Single()
            .Property!.Metadata;

        var storedTo = binding.Source.TargetKey!.Components.Single()
            .Property!.Metadata;

        foreach (var value in new[] { first, second, narrowedControl }.Distinct())
        {
            await InsertAsync(
                context,
                node.Metadata,
                new Dictionary<IProperty, object?>
                {
                    [node.Key!.Properties.Single()
                        .Metadata] = value,
                },
                cancellationToken);
        }

        await InsertAsync(
            context,
            source.Metadata,
            new Dictionary<IProperty, object?>
            {
                [source.Metadata.FindPrimaryKey()!.Properties.Single()] = 1,
                [from] = first,
                [to] = second,
            },
            cancellationToken);

        var forwardValues = ProofValues(first, second);
        await InsertAsync(context, binding.Source.Metadata, forwardValues, cancellationToken);
        await InsertAsync(context, binding.Source.Metadata, ProofValues(narrowedControl, first), cancellationToken);

        return new Endpoint(
            database,
            context,
            source,
            binding,
            from,
            to,
            storedFrom,
            storedTo,
            first,
            second,
            narrowedControl,
            forwardValues);

        Dictionary<IProperty, object?> ProofValues(
            object a,
            object b
        )
        {
            var values = new Dictionary<IProperty, object?>
            {
                [binding.Source.GraphKey!.Components.Single()
                    .Property!.Metadata] = 7L,
                [storedFrom] = a,
                [storedTo] = b,
            };

            if (source.Key is { } key)
            {
                foreach (var component in key.Components.Where(component => component.Literal is not null))
                {
                    values[binding.Source.Key!.Components[component.Index].Property!.Metadata] =
                        component.Literal!.Value;
                }
            }

            var indexedComponents = binding.Components;

            // WHY: Fill each declared proof component without changing the binding tuple.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var componentIndex = 0; componentIndex < indexedComponents.Count; componentIndex++)
            {
                var component = indexedComponents[componentIndex];
                values[component] = Guid.Empty;
            }

            if (!binding.Address.All(values.ContainsKey))
            {
                throw new InvalidOperationException("The arranged proof row must fill every address column.");
            }

            return values;
        }
    }

    private static void AssertEndpointCounts(
        Endpoint endpoint,
        (long Count, string SourceValue) forward,
        (long Count, string SourceValue) reverse,
        (long Count, string SourceValue) control
    )
    {
        Assert.Equal(GraphEndpointBindingKind.Direct, endpoint.Source.SourceKey!.BindingKind);
        Assert.Equal(GraphEndpointBindingKind.Direct, endpoint.Source.TargetKey!.BindingKind);
        Assert.Empty(endpoint.Source.Metadata.GetForeignKeys());
        Assert.NotEqual(
            endpoint.From.GetRelationalTypeMapping()
                .StoreType,
            endpoint.To.GetRelationalTypeMapping()
                .StoreType);

        var evidence = JsonSerializer.Serialize(
            new
            {
                sourceFrom = endpoint.From.GetRelationalTypeMapping()
                    .StoreType,
                sourceTo = endpoint.To.GetRelationalTypeMapping()
                    .StoreType,
                storedFrom = endpoint.StoredFrom.GetRelationalTypeMapping()
                    .StoreType,
                storedTo = endpoint.StoredTo.GetRelationalTypeMapping()
                    .StoreType,
                forward,
                reverse,
                control,
            });

        Assert.True(forward.Count == 1 && reverse.Count == 0 && control.Count == 1, evidence);
        var expected = endpoint.Second is string text
            ? Convert.ToHexString(Encoding.UTF8.GetBytes(text))
            : "1.123";

        Assert.Equal(expected, reverse.SourceValue);
        Assert.NotEqual(reverse.SourceValue, control.SourceValue);
        Assert.Empty(endpoint.Context.ChangeTracker.Entries());
        Assert.Equal(0, endpoint.Database.Probe.OpenReaders);
        Assert.Equal(0, endpoint.Database.Probe.HostConstructions);
        Assert.Equal(0, endpoint.Database.Probe.HostMaterializations);
    }

    private static async Task InsertAsync(
        NativeContext context,
        IEntityType metadata,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken
    )
    {
        var store = StoreObjectIdentifier.Table(metadata.GetTableName()!, metadata.GetSchema());
        var helper = context.GetService<ISqlGenerationHelper>();
        List<string> columns = [];
        List<string> parameters = [];
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        foreach (var (property, value) in values)
        {
            var name = $$"""@value{{parameters.Count.ToString(CultureInfo.InvariantCulture)}}""";
            columns.Add(helper.DelimitIdentifier(property.GetColumnName(store)!));
            parameters.Add(name);
            command.Parameters.Add(
                property
                    .GetRelationalTypeMapping()
                    .CreateParameter(
                        command,
                        name,
                        value,
                        property.IsNullable));
        }

        command.CommandText = $$"""
            INSERT INTO {{helper.DelimitIdentifier(store.Name, store.Schema)}} ({{string.Join(',', columns)}})
            VALUES ({{string.Join(',', parameters)}})
            """;

        await command.PrepareAsync(cancellationToken);
        Assert.True(
            Assert.IsType<MySqlCommand>(command)
                .IsPrepared);

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<(long Count, string SourceValue)> CountAsync(
        NativeContext context,
        GraphPrivateProofSchema.Binding binding,
        Dictionary<IProperty, object?> original,
        IProperty sourceFirst,
        object firstValue,
        IProperty sourceSecond,
        object secondValue,
        IProperty storedFirst,
        IProperty storedSecond,
        CancellationToken cancellationToken
    )
    {
        var table = StoreObjectIdentifier.Table(
            binding.Source.Metadata.GetTableName()!,
            binding.Source.Metadata.GetSchema());

        var helper = context.GetService<ISqlGenerationHelper>();
        List<string> predicates = [];
        string? echo = null;
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        var addressProperties = binding.Address;

        // WHY: Construct proof predicates in the declared address tuple order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var propertyIndex = 0; propertyIndex < addressProperties.Count; propertyIndex++)
        {
            var property = addressProperties[propertyIndex];
            var first = ReferenceEquals(property, storedFirst);
            var second = ReferenceEquals(property, storedSecond);
            var origin = first switch
            {
                true => sourceFirst,
                _ when second => sourceSecond,
                _ => property,
            };

            var value = first switch
            {
                true => firstValue,
                _ when second => secondValue,
                _ => original[property],
            };

            var name = $$"""@value{{predicates.Count.ToString(CultureInfo.InvariantCulture)}}""";
            command.Parameters.Add(
                origin
                    .GetRelationalTypeMapping()
                    .CreateParameter(
                        command,
                        name,
                        value,
                        origin.IsNullable));

            predicates.Add($$"""{{helper.DelimitIdentifier(property.GetColumnName(table)!)}}={{name}}""");

            if (first)
            {
                echo = value is string
                    ? $$"""HEX({{name}})"""
                    : $$"""CAST({{name}} AS CHAR)""";
            }
        }

        var projection = echo ?? throw new InvalidOperationException("The actual stored endpoint was not selected.");
        command.CommandText = $$"""
            SELECT COUNT(*),{{projection}}
            FROM {{helper.DelimitIdentifier(table.Name, table.Schema)}}
            WHERE {{string.Join(" AND ", predicates)}}
            """;

        await command.PrepareAsync(cancellationToken);
        Assert.True(
            Assert.IsType<MySqlCommand>(command)
                .IsPrepared);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var native = Assert.IsType<MySqlDataReader>(reader);
        Assert.True(await native.ReadAsync(cancellationToken));
        var result = (native.GetInt64(0), native.GetString(1));
        Assert.False(await native.ReadAsync(cancellationToken));
        Assert.False(await native.NextResultAsync(cancellationToken));

        return result;
    }

    internal static void ConfigureString(
        ModelBuilder model
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<StringNode>()
            .ToTable("DomainStringNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<StringNode>()
            .Property(row => row.Id)
            .HasMaxLength(128);

        model
            .Entity<StringEdge>()
            .ToTable("DomainStringEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<StringEdge>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<StringEdge>()
            .Property(row => row.From)
            .HasMaxLength(32)
            .IsRequired();

        model
            .Entity<StringEdge>()
            .Property(row => row.To)
            .HasMaxLength(64)
            .IsRequired();

        model.HasGraph<StringGraph>(graph =>
        {
            graph
                .IsUndirected()
                .FixedInstance(7L);

            graph.HostNodes<StringNode>(node => node.HasNodeKey(row => row.Id));
            graph.Edges<StringEdge>(edge => edge
                .HasSource(row => row.From)
                .HasTarget(row => row.To)
                .WhereSource(row => row.Id > 0)
                .PrivateProofs(proof => proof
                    .Version()
                    .ToTable("DomainStringProofs")));
        });
    }

    internal static void ConfigureDecimal(
        ModelBuilder model
    )
    {
        model
            .Entity<DecimalNode>()
            .ToTable("DomainDecimalNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<DecimalNode>()
            .Property(row => row.Id)
            .HasPrecision(10, 3)
            .ValueGeneratedNever();

        model
            .Entity<DecimalEdge>()
            .ToTable("DomainDecimalEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<DecimalEdge>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<DecimalEdge>()
            .Property(row => row.From)
            .HasPrecision(10, 2);

        model
            .Entity<DecimalEdge>()
            .Property(row => row.To)
            .HasPrecision(10, 3);

        model.HasGraph<DecimalGraph>(graph =>
        {
            graph
                .IsUndirected()
                .FixedInstance(7L);

            graph.HostNodes<DecimalNode>(node => node.HasNodeKey(row => row.Id));
            graph.Edges<DecimalEdge>(edge => edge
                .HasSource(row => row.From)
                .HasTarget(row => row.To)
                .WhereSource(row => row.Id > 0)
                .PrivateProofs(proof => proof
                    .Version()
                    .ToTable("DomainDecimalProofs")));
        });
    }

    // WHY: Mapped column values carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Holds one arranged endpoint pair, its stored proof row and the native resources it reads.</summary>
    private sealed record Endpoint(
        NativeDatabase Database,
        NativeContext Context,
        GraphSourceDescriptor Source,
        GraphPrivateProofSchema.Binding Binding,
        IProperty From,
        IProperty To,
        IProperty StoredFrom,
        IProperty StoredTo,
        object First,
        object Second,
        object NarrowedControl,
        Dictionary<IProperty, object?> ForwardValues
    );

    /// <summary>Uses direct native text endpoints with differing capacities.</summary>
    public sealed class StringGraph : GraphAccess<long, string>;

    /// <summary>Uses direct native decimal endpoints with differing scales.</summary>
    public sealed class DecimalGraph : GraphAccess<long, decimal>;

    /// <summary>Supplies native text graph identities.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class StringNode : INativeHostEntity
    {
        /// <summary>Records forbidden Host construction.</summary>
        public StringNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the actual native text identity.</summary>
        public string Id { get; set; } = string.Empty;
    }

    /// <summary>Supplies native decimal graph identities.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class DecimalNode : INativeHostEntity
    {
        /// <summary>Records forbidden Host construction.</summary>
        public DecimalNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the actual native decimal identity.</summary>
        public decimal Id { get; set; }
    }

    /// <summary>Supplies the actual direct text endpoint fields.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class StringEdge : INativeHostEntity
    {
        /// <summary>Records forbidden Host construction.</summary>
        public StringEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical locator.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the smaller-capacity endpoint.</summary>
        public string From { get; set; } = string.Empty;

        /// <summary>Gets or sets the larger-capacity endpoint.</summary>
        public string To { get; set; } = string.Empty;
    }

    /// <summary>Supplies the actual direct decimal endpoint fields.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class DecimalEdge : INativeHostEntity
    {
        /// <summary>Records forbidden Host construction.</summary>
        public DecimalEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical locator.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the two-place endpoint.</summary>
        public decimal From { get; set; }

        /// <summary>Gets or sets the three-place endpoint.</summary>
        public decimal To { get; set; }
    }
}
