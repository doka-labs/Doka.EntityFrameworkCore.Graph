namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriteReadBasisTests
{
    private static MySqlGraphWriterSourceQuery.BoundRoot Address(
        MySqlGraphMutationScope frame,
        GraphSourceDescriptor source,
        Guid id,
        bool updateLock = false
    ) => MySqlGraphWriterSourceQuery.BindAddress(
        frame,
        source,
        GraphInstanceKey.Of(s_scope),
        [source.Metadata.FindProperty("PublicId")!],
        [id],
        updateLock
            ? MySqlGraphWriterLock.Update
            : MySqlGraphWriterLock.Share);

    private static async Task OpenProfileAsync(
        NativeContext context,
        bool snapshot,
        CancellationToken cancellationToken
    )
    {
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MySqlTestSessionFacts.ApplySnapshotProfileAsync(context, snapshot, cancellationToken);
    }

    internal static WriterReadBasisContext Observer(
        NativeDatabase database
    )
    {
        var options = new DbContextOptionsBuilder<WriterReadBasisContext>();
        database.ConfigureOptions(
            options,
            false,
            true,
            configureServices: static services =>
                services.Replace(
                    ServiceDescriptor.Singleton<
                        IModelCacheKeyFactory, WriterReadBasisModelCacheKeyFactory>()));

        var observer = new WriterReadBasisContext(options.Options, WriterReadFilterProfile.Flat)
        {
            NativeLockObservationGate = database.NativeLockObservationGate,
        };

        database.TrackContext(observer);

        return observer;
    }

    private static Guid IdFor(
        int value
    ) => new(value, 0, 0, new byte[8]);

    private static void Configure(
        ModelBuilder model,
        string profile,
        SuccessorMaterialization? materialization = null
    )
    {
        model
            .Entity<CurrentScope>()
            .ToTable("CurrentScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Tenant,
                row.Graph,
            });

        var row = profile is "shared"
            ? model.SharedTypeEntity<CurrentRow>(SharedName)
            : model.Entity<CurrentRow>();

        row
            .ToTable("CurrentNodes")
            .UseStorageEngine("InnoDB");

        if (profile is "uint")
        {
            row.HasKey(value => new
            {
                value.Tenant,
                value.Graph,
                value.UIntId,
            });

            row
                .Property(value => value.UIntId)
                .ValueGeneratedNever();
        }
        else
        {
            row.Ignore(value => value.UIntId);
        }

        if (profile is "ulong")
        {
            row.HasKey(value => new
            {
                value.Tenant,
                value.Graph,
                value.ULongId,
            });

            row
                .Property(value => value.ULongId)
                .ValueGeneratedNever();
        }
        else
        {
            row.Ignore(value => value.ULongId);
        }

        if (profile is not ("uint" or "ulong"))
        {
            row.HasKey(value => new
            {
                value.Tenant,
                value.Graph,
                value.StorageId,
            });
        }

        row
            .Property(value => value.StorageId)
            .ValueGeneratedNever();

        row
            .Property(value => value.PublicId)
            .ValueGeneratedNever();

        row
            .Property(value => value.Payload)
            .HasMaxLength(512);

        if (materialization is not null)
        {
            // WHY: Native key snapshots do not call Host comparers. A real model decoder failure
            // exercises successor row ownership without reintroducing key decoding or reencoding.
            row
                .Property(value => value.Payload)
                .HasConversion(
                    new ValueConverter<string?, string?>(
                        value => value,
                        value => value == null
                            ? null
                            : materialization.Decode(value)));
        }

        row.HasAlternateKey(value => new
        {
            value.Tenant,
            value.Graph,
            value.PublicId,
        });

        row.HasQueryFilter("SoftDelete", value => !value.Deleted);

        if (profile.StartsWith("global-", StringComparison.Ordinal))
        {
            row.HasQueryFilter("Volatile", Predicate(profile[7..]));
        }

        if (profile is "converted")
        {
            // WHY: Doka configures charset on the actual table. Converted GUIDs and their endpoints
            // need the same ASCII character domain for their explicit binary comparison.
            row.HasCharSet("ascii");
            row
                .Property(value => value.PublicId)
                .HasConversion<string>()
                .HasColumnType("char(36)")
                .UseCollation("ascii_bin");
        }

        if (profile is "tph")
        {
            row
                .HasDiscriminator<string>("RowKind")
                .HasValue<CurrentLeaf>("leaf")
                .HasValue<CurrentSibling>("sibling");

            model
                .Entity<CurrentLeaf>()
                .Property(value => value.Note)
                .HasMaxLength(512);
        }
        else
        {
            model.Ignore<CurrentLeaf>();
            model.Ignore<CurrentSibling>();
        }

        model
            .Entity<CurrentEdge>()
            .ToTable("CurrentEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(value => new
            {
                value.Tenant,
                value.Graph,
                value.StorageId,
            });

        model
            .Entity<CurrentEdge>()
            .Property(value => value.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<EngineProbe>()
            .ToTable("EngineProbe")
            .UseStorageEngine("MyISAM")
            .HasKey(value => value.Id);

        if (profile is "converted")
        {
            model
                .Entity<CurrentEdge>()
                .HasCharSet("ascii");

            model
                .Entity<CurrentEdge>()
                .Property(value => value.From)
                .HasConversion<string>()
                .HasColumnType("char(36)")
                .UseCollation("ascii_bin");

            model
                .Entity<CurrentEdge>()
                .Property(value => value.To)
                .HasConversion<string>()
                .HasColumnType("char(36)")
                .UseCollation("ascii_bin");
        }

        var scope = GraphKey.Components(
            (CurrentScopeKey value) => new
            {
                value.Tenant,
                value.Graph,
            },
            parts => new CurrentScopeKey(parts.Tenant, parts.Graph));

        var key = GraphKey.Components(
            (CurrentNodeKey value) => new
            {
                value.Kind,
                value.Id,
            },
            parts => new CurrentNodeKey(parts.Kind, parts.Id));

        model.HasGraph<CurrentGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<CurrentScope>(source => source
                .HasGraphKey(
                    scope,
                    value => new
                    {
                        value.Tenant,
                        value.Graph,
                    }));

            if (profile is "tph")
            {
                graph.HostNodes<CurrentLeaf>(source => source
                    .HasGraphKey(
                        scope,
                        value => new
                        {
                            value.Tenant,
                            value.Graph,
                        })
                    .HasNodeKey(
                        key,
                        value => new
                        {
                            Kind = (byte)0,
                            Id = value.PublicId,
                        })
                    .WhereSource(value => value.Enabled));
            }
            else if (profile is "shared")
            {
                graph.HostNodes<CurrentRow>(
                    SharedName,
                    source => source
                        .HasGraphKey(
                            scope,
                            value => new
                            {
                                value.Tenant,
                                value.Graph,
                            })
                        .HasNodeKey(
                            key,
                            value => new
                            {
                                Kind = (byte)0,
                                Id = value.PublicId,
                            })
                        .WhereSource(value => value.Enabled));
            }
            else
            {
                graph.HostNodes<CurrentRow>(source => source
                    .HasGraphKey(
                        scope,
                        value => new
                        {
                            value.Tenant,
                            value.Graph,
                        })
                    .HasNodeKey(
                        key,
                        value => new
                        {
                            Kind = (byte)0,
                            Id = value.PublicId,
                        })
                    .WhereSource(Predicate(profile)));
            }

            graph.Edges<CurrentEdge>(source => source
                .HasGraphKey(
                    scope,
                    value => new
                    {
                        value.Tenant,
                        value.Graph,
                    })
                .HasSource(
                    key,
                    value => new
                    {
                        Kind = (byte)0,
                        Id = value.From,
                    })
                .HasTarget(
                    key,
                    value => new
                    {
                        Kind = (byte)0,
                        Id = value.To,
                    }));
        });
    }

    private static Expression<Func<CurrentRow, bool>> Predicate(
        string profile
    )
    {
        // WHY: The stable predicate must retain its captured EF parameter instead of becoming a query literal.
        // ReSharper disable once ConvertToConstant.Local
        var minimum = 102L;

        return profile switch
        {
            "random" => value => value.Enabled && EF.Functions.Random() >= 0,
            "utc" => value => value.Enabled && DateTime.UtcNow > DateTime.MinValue,
            "local" => value => value.Enabled && DateTime.Now > DateTime.MinValue,
            "today" => value => value.Enabled && DateTime.Today > DateTime.MinValue,
            "offset-utc" => value => value.Enabled && DateTimeOffset.UtcNow > DateTimeOffset.MinValue,
            "offset-local" => value => value.Enabled && DateTimeOffset.Now > DateTimeOffset.MinValue,
            "stable" => value => value.Enabled && value.StorageId >= minimum && EF.Functions.Like(value.Payload!, "%"),
            _ => value => value.Enabled,
        };
    }

    private static bool IsProtectedScalar(
        DbCommand command
    ) => command.CommandText.Contains("CurrentNodes", StringComparison.Ordinal)
        && command.CommandText.Contains("LOCK IN SHARE MODE", StringComparison.Ordinal);

    /// <summary>Fails the real successor model decoder after a successful first native page.</summary>
    private sealed class SuccessorMaterialization
    {
        internal bool ThrowNext { get; set; }
        internal int Calls { get; private set; }
        internal Exception Failure { get; } = new InvalidOperationException("The successor model decoder failed.");

        internal string Decode(
            string value
        )
        {
            Calls++;

            if (ThrowNext)
            {
                ThrowNext = false;

                throw Failure;
            }

            return value;
        }
    }
}
