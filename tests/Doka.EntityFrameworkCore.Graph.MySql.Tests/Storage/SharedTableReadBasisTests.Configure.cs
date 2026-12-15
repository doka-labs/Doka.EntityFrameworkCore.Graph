namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class SharedTableReadBasisTests
{
    private static void Configure(
        ModelBuilder model,
        bool required,
        bool principal,
        bool configured,
        bool dependencies = false,
        bool coverDependency = true,
        bool filters = true,
        bool nullablePresence = false,
        bool compactOriginals = false
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        ConfigureOwnersAndNodes(model);
        ConfigureSharedRows(model, nullablePresence);
        ConfigureDetailRelation(model, required, filters);
        ConfigureRules(model, dependencies);
        ConfigureGraphColumns(model);
        ConfigureSharedGraph(model, principal, configured, dependencies, coverDependency, compactOriginals);
        ConfigureAliasGraph(model);
    }

    private static void ConfigureOwnersAndNodes(
        ModelBuilder model
    )
    {
        model
            .Entity<Owner>()
            .ToTable("SharedOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Owner>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Owner>()
            .Property(row => row.Version)
            .HasMaxLength(80);

        model
            .Entity<Node>()
            .ToTable("SharedNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Node>()
            .Property(row => row.Id)
            .ValueGeneratedNever();
    }

    private static void ConfigureSharedRows(
        ModelBuilder model,
        bool nullablePresence
    )
    {
        model
            .Entity<Principal>()
            .ToTable("SharedRows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Partition,
                row.Storage,
            });

        model
            .Entity<Detail>()
            .ToTable("SharedRows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Partition,
                row.Storage,
            });

        model
            .Entity<Principal>()
            .Property(row => row.Partition)
            .HasMaxLength(16);

        model
            .Entity<Detail>()
            .Property(row => row.Partition)
            .HasMaxLength(16);

        model
            .Entity<Principal>()
            .Property(row => row.Storage)
            .ValueGeneratedNever()
            .HasConversion(new ValueConverter<long, long>(value => value, value => 100L));

        model
            .Entity<Detail>()
            .Property(row => row.Storage)
            .ValueGeneratedNever()
            .HasConversion(new ValueConverter<long, long>(value => value, value => 100L));

        model
            .Entity<Principal>()
            .Property(row => row.Payload)
            .HasColumnName("SharedPayload")
            .HasConversion(new PrincipalPayloadConverter());

        model
            .Entity<Detail>()
            .Property(row => row.Payload)
            .HasColumnName("SharedPayload")
            .HasConversion(new NullPayloadConverter());

        model
            .Entity<Principal>()
            .Property<int?>("payload")
            .HasColumnName("CasePayload");

        model
            .Entity<Detail>()
            .Property<int?>("payload")
            .HasColumnName("CasePayload");

        if (nullablePresence)
        {
            model
                .Entity<Detail>()
                .Ignore(row => row.Cost);

            model
                .Entity<Detail>()
                .Ignore(row => row.PresenceMarker);

            model
                .Entity<Detail>()
                .Property<int?>("NullablePresence");
        }
    }

    private static void ConfigureDetailRelation(
        ModelBuilder model,
        bool required,
        bool filters
    )
    {
        model
            .Entity<Principal>()
            .HasOne(row => row.Detail)
            .WithOne()
            .HasForeignKey<Detail>(row => new
            {
                row.Partition,
                row.Storage,
            });

        model
            .Entity<Principal>()
            .Navigation(row => row.Detail)
            .IsRequired(required);

        if (filters)
        {
            model
                .Entity<Principal>()
                .HasQueryFilter("principal-visibility", row => row.Visible);

            model
                .Entity<Detail>()
                .HasQueryFilter("dependent-visibility", row => row.Visible);
        }
    }

    private static void ConfigureRules(
        ModelBuilder model,
        bool dependencies
    )
    {
        if (dependencies)
        {
            model
                .Entity<Rule>()
                .ToTable("SharedRules")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<Rule>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<Rule>()
                .Property(row => row.Partition)
                .HasMaxLength(16);

            model
                .Entity<Rule>()
                .HasQueryFilter(row => row.Visible);

            model
                .Entity<Rule>()
                .HasOne<Detail>()
                .WithMany(row => row.Rules)
                .HasForeignKey(row => new
                {
                    row.Partition,
                    row.Storage,
                });
        }
        else
        {
            model.Ignore<Rule>();
            model
                .Entity<Detail>()
                .Ignore(row => row.Rules);
        }
    }

    private static void ConfigureGraphColumns(
        ModelBuilder model
    )
    {
        foreach (var type in new[] { typeof(Principal), typeof(Detail) })
        {
            foreach (var name in new[]
                {
                    "GraphId",
                    "Id",
                    "From",
                    "To",
                    "Visible",
                    "Enabled",
                })
            {
                model
                    .Entity(type)
                    .Property(name)
                    .HasColumnName(name);
            }
        }
    }

    private static void ConfigureSharedGraph(
        ModelBuilder model,
        bool principal,
        bool configured,
        bool dependencies,
        bool coverDependency,
        bool compactOriginals
    )
    {
        model.HasGraph<SharedGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<Owner>(source => source
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Version)
                .HasIncarnation(row => row.Incarnation));

            graph.Nodes<Node>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            if (principal)
            {
                graph.Edges<Principal>(source => source
                    .HasGraphKey(row => row.GraphId)
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.From)
                    .HasTarget(row => row.To)
                    .WhereSource(row => row.Enabled));
            }
            else
            {
                graph.Edges<Detail>(source =>
                {
                    source
                        .HasGraphKey(row => row.GraphId)
                        .HasEdgeKey(row => row.Id)
                        .HasSource(row => row.From)
                        .HasTarget(row => row.To);

                    if (dependencies)
                    {
                        source.WhereSource(row => row.Enabled && row.Rules.Any(rule => rule.Enabled));
                    }
                    else
                    {
                        source.WhereSource(row => row.Enabled);
                    }
                });
            }

            if (configured)
            {
                graph.HasHostReadProof<long>(
                    "shared-read",
                    proof =>
                    {
                        var owner = proof
                            .FromInstance<Owner>()
                            .Nodes<Node>();

                        if (principal)
                        {
                            owner.Edges<Principal>();
                        }
                        else
                        {
                            owner.Edges<Detail>();
                        }

                        if (dependencies && coverDependency)
                        {
                            owner.Dependency<Rule>(row => row.GraphId);
                        }
                    });
            }

            graph.Adjacency(storage =>
            {
                storage.ToTables("SharedAdj_");

                if (compactOriginals)
                {
                    storage.CompactOriginalReferences();
                }
            });
        });
    }

    private static void ConfigureAliasGraph(
        ModelBuilder model
    )
    {
        model.HasGraph<AliasGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<Owner>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<Node>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<Principal>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.From)
                .HasTarget(row => row.To)
                .WhereSource(row => row.Enabled));
        });
    }

    private sealed class SourceBarrier : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal bool Armed { get; set; }
        internal Task Reached => _reached.Task;
        internal void Release() => _released.TrySetResult();

        /// <inheritdoc />
        public override async ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed
                && eventData.CommandSource is CommandSource.LinqQuery
                && command.CommandText.Contains("SharedRows", StringComparison.Ordinal))
            {
                _reached.TrySetResult();
                await _released.Task;
            }

            return result;
        }
    }

    private sealed class DisposeFailure : ForwardingDbDataReader
    {
        private readonly Exception _failure;

        public DisposeFailure(
            DbDataReader inner,
            Exception failure
        ) : base(inner)
        {
            _failure = failure;
        }

        /// <inheritdoc />
        protected override async ValueTask DisposeReaderAsync()
        {
            await Inner.DisposeAsync();

            throw _failure;
        }
    }

    private sealed class PayloadCounter : IDisposable
    {
        private readonly PayloadCounter? _previous = s_payloadReads.Value;

        internal PayloadCounter()
        {
            s_payloadReads.Value = this;
        }

        internal int Calls { get; set; }

        public void Dispose() => s_payloadReads.Value = _previous;
    }

    /// <summary>Provides actual context-valued named filters on the same shared physical model.</summary>
    public sealed class FilteredContext : DbContext
    {
        public FilteredContext(
            DbContextOptions<FilteredContext> options
        ) : base(options) { }

        /// <summary>Gets or sets the actual context-owned filter operand.</summary>
        public long CurrentGraph { get; init; }

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            Configure(modelBuilder, false, false, true);
            modelBuilder
                .Entity<Detail>()
                .HasQueryFilter("runtime-domain", row => row.GraphId == CurrentGraph);
        }
    }
}
