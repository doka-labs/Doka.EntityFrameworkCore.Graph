namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphConfiguredValueValidationTests
{
    private static void ConfigureSimpleOwner(
        ModelBuilder model,
        bool atomic,
        bool named = false
    )
    {
        ConfigureSimpleEdgeTables(model, named);
        ConfigureSimpleWindowTable(model, atomic);
        var shape = GraphKey.Components(
            (SimpleEdgeKey<int> key) => new
            {
                Target = key.Second,
                Mode = key.Kind,
                Origin = key.First,
            },
            parts => new SimpleEdgeKey<int>(parts.Origin, parts.Target, parts.Mode));

        if (named)
        {
            model.HasGraph<NamedSimpleValueGraph>(ConfigureGraph);
        }
        else
        {
            model.HasGraph<SimpleValueGraph>(ConfigureGraph);
        }

        void ConfigureGraph<TGraph>(
            GraphModelBuilder<TGraph> graph
        )
            where TGraph : GraphAccess
        {
            graph.IsMixed();

            if (named)
            {
                graph.IsMultigraph();
            }

            graph.Instances<ValueInstance>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<ValueNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<SimpleValueEdge>(source =>
            {
                source
                    .HasGraphKey(row => row.GraphId)
                    .HasSource(row => row.From)
                    .HasTarget(row => row.To)
                    .HasKind(row => row.Kind, "D", "U");

                if (named)
                {
                    source.HasEdgeKey(row => row.NamedKey);
                }

                source.Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<SimpleValueWindow>(window =>
                    {
                        window
                            .HasGraphKey(row => row.GraphId)
                            .HasWindow(row => row.Start, row => row.End);

                        if (atomic)
                        {
                            window.HasEdgeKey(row => row.Owner);
                        }
                        else
                        {
                            window.HasEdgeKey(
                                shape,
                                row => new
                                {
                                    Target = row.Second,
                                    Mode = row.Direction,
                                    Origin = row.First,
                                });
                        }
                    }));
            });
        }
    }

    private static void ConfigureSimpleEdgeTables(
        ModelBuilder model,
        bool named
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<ValueInstance>()
            .ToTable("ValueGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ValueInstance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<ValueNode>()
            .ToTable("ValueNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ValueNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<SimpleValueEdge>()
            .ToTable("SimpleValueEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<SimpleValueEdge>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<SimpleValueEdge>()
            .Property(row => row.Kind)
            .HasMaxLength(1)
            .IsRequired();

        if (named)
        {
            model
                .Entity<SimpleValueEdge>()
                .Property(row => row.NamedKey)
                .HasMaxLength(96)
                .HasConversion(
                    new ValueConverter<SimpleEdgeKey<int>, string>(
                        value => EncodeSimple(value),
                        value => DecodeSimple(value)));
        }
        else
        {
            model
                .Entity<SimpleValueEdge>()
                .Ignore(row => row.NamedKey);
        }
    }

    private static void ConfigureSimpleWindowTable(
        ModelBuilder model,
        bool atomic
    )
    {
        model
            .Entity<SimpleValueWindow>()
            .ToTable("SimpleValueWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<SimpleValueWindow>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<SimpleValueWindow>()
            .Property(row => row.End)
            .HasConversion(
                new ValueConverter<DateTime, DateTime>(value => value.AddHours(4), value => value.AddHours(-4)));

        if (atomic)
        {
            model
                .Entity<SimpleValueWindow>()
                .Ignore(row => row.First)
                .Ignore(row => row.Second)
                .Ignore(row => row.Direction);

            model
                .Entity<SimpleValueWindow>()
                .Property(row => row.Owner)
                .HasMaxLength(96)
                .HasConversion(
                    new ValueConverter<SimpleEdgeKey<int>, string>(
                        value => EncodeSimple(value),
                        value => DecodeSimple(value)));
        }
        else
        {
            model
                .Entity<SimpleValueWindow>()
                .Ignore(row => row.Owner);
        }
    }

    private static void ConfigureCompositeOwner(
        ModelBuilder model
    )
    {
        ConfigureCompositeTables(model);
        var scope = GraphKey.Components(
            (ValueScopeKey key) => new
            {
                key.Tenant,
                key.Graph,
            },
            parts => new ValueScopeKey(parts.Tenant, parts.Graph));

        var owner = GraphKey.Components(
            (ValueCompositeEdgeKey key) => new
            {
                key.Class,
                key.Code,
            },
            parts => new ValueCompositeEdgeKey(parts.Class, parts.Code));

        model.HasGraph<CompositeValueGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<CompositeValueInstance>(source => source.HasGraphKey(
                scope,
                row => new
                {
                    row.Tenant,
                    row.Graph,
                }));

            graph.Nodes<CompositeValueNode>(source => source
                .HasGraphKey(
                    scope,
                    row => new
                    {
                        row.Tenant,
                        row.Graph,
                    })
                .HasNodeKey(row => row.Id));

            graph.Edges<CompositeValueEdge>(source => source
                .HasGraphKey(
                    scope,
                    row => new
                    {
                        row.Tenant,
                        row.Graph,
                    })
                .HasEdgeKey(
                    owner,
                    row => new
                    {
                        row.Class,
                        row.Code,
                    })
                .HasSource(row => row.From)
                .HasTarget(row => row.To)
                .WhereSource(row => row.Enabled)
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<CompositeValueWindow>(window => window
                        .HasGraphKey(
                            scope,
                            row => new
                            {
                                row.Tenant,
                                row.Graph,
                            })
                        .HasEdgeKey(
                            owner,
                            row => new
                            {
                                row.Class,
                                row.Code,
                            })
                        .HasWindow(row => row.Start, row => row.End))));
        });
    }

    private static void ConfigureCompositeTables(
        ModelBuilder model
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<CompositeValueInstance>()
            .ToTable("CompositeValueScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Tenant,
                row.Graph,
            });

        model
            .Entity<CompositeValueNode>()
            .ToTable("CompositeValueNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CompositeValueNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<CompositeValueEdge>()
            .ToTable("CompositeValueEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Storage);

        model
            .Entity<CompositeValueEdge>()
            .Property(row => row.Storage)
            .ValueGeneratedNever();

        model
            .Entity<CompositeValueWindow>()
            .ToTable("CompositeValueWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CompositeValueWindow>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var converter = new ValueConverter<ValueCode, string>(value => value.Value, value => new ValueCode(value));
        model
            .Entity<CompositeValueEdge>()
            .Property(row => row.Code)
            .HasConversion(converter)
            .HasMaxLength(96);

        model
            .Entity<CompositeValueWindow>()
            .Property(row => row.Code)
            .HasConversion(converter)
            .HasMaxLength(96);

        model
            .Entity<CompositeValueWindow>()
            .Property(row => row.End)
            .HasConversion(
                new ValueConverter<DateTime, DateTime>(value => value.AddHours(4), value => value.AddHours(-4)));
    }

    private static string EncodeSimple(
        SimpleEdgeKey<int> key
    ) => key.First.ToString(CultureInfo.InvariantCulture)
        + "|"
        + key.Second.ToString(CultureInfo.InvariantCulture)
        + "|"
        + ((int)key.Kind).ToString(CultureInfo.InvariantCulture);

    private static SimpleEdgeKey<int> DecodeSimple(
        string value
    )
    {
        var parts = value.Split('|');

        return new SimpleEdgeKey<int>(
            int.Parse(parts[0], CultureInfo.InvariantCulture),
            int.Parse(parts[1], CultureInfo.InvariantCulture),
            (EdgeKind)int.Parse(parts[2], CultureInfo.InvariantCulture));
    }
}
