namespace Doka.EntityFrameworkCore.Graph.Tests;

public static partial class MappingDefinitions
{
    public static void ConfigureFamily(
        ModelBuilder model
    )
    {
        model
            .Entity<FamilyTree>()
            .ToTable("FamilyTrees")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<FamilyUser>()
            .ToTable("FamilyUsers")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<FamilyUser>()
            .Property(row => row.DisplayName)
            .HasMaxLength(200);

        model
            .Entity<FamilyMember>()
            .ToTable("FamilyMembers")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.FamilyTreeId,
                row.UserId,
            });

        model
            .Entity<FamilyMember>()
            .HasOne(row => row.User)
            .WithMany()
            .HasForeignKey(row => row.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<FamilyRelation>()
            .ToTable("FamilyRelations")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.FamilyTreeId,
                row.ParentUserId,
                row.ChildUserId,
            });

        model.HasGraph<FamilyGraph>(graph =>
        {
            graph
                .HasIdentity("family")
                .IsDirected();

            graph.Instances<FamilyTree>(instance => instance
                .GraphOwned()
                .HasGraphKey(row => row.Id));

            graph.Nodes<FamilyMember>(node => node
                .HasGraphKey(row => row.FamilyTreeId)
                .HasNodeKey(row => row.UserId)
                .HasEntity(row => row.User));

            graph.Edges<FamilyRelation>(edge => edge
                .HasGraphKey(row => row.FamilyTreeId)
                .HasSource(row => row.ParentUserId)
                .HasTarget(row => row.ChildUserId));
        });
    }

    public static void ConfigureScim(
        ModelBuilder model
    ) => ConfigureScim(model, false);

    public static void ConfigureOptionalScim(
        ModelBuilder model
    ) => ConfigureScim(model, true);

    private static void ConfigureScim(
        ModelBuilder model,
        bool optionalProjections
    )
    {
        ConfigureScimResources(model);
        ConfigureScimPrincipals(model);
        ConfigureScimMemberships(model);
        ConfigureScimConcurrencyTokens(model);
        ConfigureScimGraph(model, optionalProjections);
    }

    private static void ConfigureScimResources(
        ModelBuilder model
    )
    {
        model
            .Entity<SourceScope>()
            .ToTable("SourceScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.TenantId,
                row.SourceId,
            });

        model
            .Entity<ResourceRow>()
            .ToTable("Resources")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.TenantId,
                row.SourceId,
                row.Kind,
                row.LocalId,
            });
    }

    private static void ConfigureScimPrincipals(
        ModelBuilder model
    )
    {
        model
            .Entity<ScimUser>()
            .ToTable("ScimUsers", table => table.HasCheckConstraint("CK_ScimUserKind", "Kind = 0"))
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.TenantId,
                row.SourceId,
                row.Kind,
                row.LocalId,
            });

        model
            .Entity<ScimUser>()
            .Property(row => row.Kind)
            .HasDefaultValue((byte)0);

        model
            .Entity<ScimUser>()
            .Property(row => row.UserName)
            .HasMaxLength(200);

        model
            .Entity<ScimUser>()
            .HasOne<ResourceRow>()
            .WithOne(row => row.User)
            .HasForeignKey<ScimUser>(row => new
            {
                row.TenantId,
                row.SourceId,
                row.Kind,
                row.LocalId,
            })
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<ScimGroup>()
            .ToTable("ScimGroups", table => table.HasCheckConstraint("CK_ScimGroupKind", "Kind = 1"))
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.TenantId,
                row.SourceId,
                row.Kind,
                row.LocalId,
            });

        model
            .Entity<ScimGroup>()
            .Property(row => row.Kind)
            .HasDefaultValue((byte)1);

        model
            .Entity<ScimGroup>()
            .Property(row => row.DisplayName)
            .HasMaxLength(200);

        model
            .Entity<ScimGroup>()
            .HasOne<ResourceRow>()
            .WithOne(row => row.Group)
            .HasForeignKey<ScimGroup>(row => new
            {
                row.TenantId,
                row.SourceId,
                row.Kind,
                row.LocalId,
            })
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static void ConfigureScimMemberships(
        ModelBuilder model
    )
    {
        model
            .Entity<MembershipRow>()
            .ToTable("Memberships")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.TenantId,
                row.SourceId,
                row.Id,
            });

        model
            .Entity<MembershipRow>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<MembershipRow>()
            .Property(row => row.Origin)
            .HasMaxLength(100)
            .HasDefaultValue("scim");

        model
            .Entity<MembershipRow>()
            .Property(row => row.Note)
            .HasMaxLength(500);

        model
            .Entity<MembershipRow>()
            .Property(row => row.Cost)
            .HasPrecision(28, 8);

        model
            .Entity<MembershipRow>()
            .HasOne(row => row.Member)
            .WithMany()
            .HasForeignKey(row => new
            {
                row.TenantId,
                row.SourceId,
                row.MemberKind,
                row.MemberLocalId,
            })
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<MembershipRow>()
            .HasOne(row => row.Group)
            .WithMany()
            .HasForeignKey(row => new
            {
                row.TenantId,
                row.SourceId,
                row.GroupKind,
                row.GroupLocalId,
            })
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static void ConfigureScimConcurrencyTokens(
        ModelBuilder model
    )
    {
        model
            .Entity<SourceScope>()
            .Property(row => row.Revision)
            .IsConcurrencyToken();

        model
            .Entity<ResourceRow>()
            .Property(row => row.Revision)
            .IsConcurrencyToken();

        model
            .Entity<MembershipRow>()
            .Property(row => row.Revision)
            .IsConcurrencyToken();
    }

    private static void ConfigureScimGraph(
        ModelBuilder model,
        bool optionalProjections
    )
    {
        var scope = GraphKey.Components(
            (ScopeKey key) => new
            {
                key.TenantId,
                key.SourceId,
            },
            parts => new ScopeKey(parts.TenantId, parts.SourceId));

        var node = GraphKey.Components(
            (ResourceKey key) => new
            {
                key.Kind,
                key.LocalId,
            },
            parts => new ResourceKey(parts.Kind, parts.LocalId));

        model.HasGraph<ScimGraph>(graph =>
        {
            graph
                .HasIdentity("scim-memberships")
                .IsDirected()
                .IsMultigraph();

            graph.Instances<SourceScope>(instance => instance
                .HasGraphKey(
                    scope,
                    row => new
                    {
                        row.TenantId,
                        row.SourceId,
                    })
                .WhereSource(row => row.IsActive)
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation));

            graph.HostNodes<ResourceRow>(nodes =>
            {
                nodes
                    .HasGraphKey(
                        scope,
                        row => new
                        {
                            row.TenantId,
                            row.SourceId,
                        })
                    .HasNodeKey(
                        node,
                        row => new
                        {
                            row.Kind,
                            row.LocalId,
                        })
                    .HasVersion(row => row.Revision)
                    .HasIncarnation(row => row.Incarnation)
                    .DefaultOrder(order => order.Descending(row => row.Kind));

                ConfigureScimProjections(nodes, optionalProjections);
            });

            graph.Edges<MembershipRow>(edges => ConfigureScimEdgeValues(
                edges
                    .HasGraphKey(
                        scope,
                        row => new
                        {
                            row.TenantId,
                            row.SourceId,
                        })
                    .HasEdgeKey(row => row.Id)
                    .HasSourceReference(row => row.Member)
                    .HasTargetReference(row => row.Group)
                    .HasVersion(row => row.Revision)
                    .HasIncarnation(row => row.Incarnation)));
        });
    }

    private static void ConfigureScimProjections(
        NodeBuilder<ResourceRow> nodes,
        bool optionalProjections
    )
    {
        if (optionalProjections)
        {
            nodes
                .HasOptionalEntity(row => row.User, row => row.Kind == 0)
                .HasOptionalEntity(row => row.Group, row => row.Kind == 1);
        }
        else
        {
            nodes
                .HasEntity(row => row.User!, row => row.Kind == 0)
                .HasEntity(row => row.Group!, row => row.Kind == 1);
        }
    }

    private static void ConfigureScimEdgeValues(
        EdgeBuilder<MembershipRow> edges
    )
    {
        edges
            .HasData(
                ScimGraph.Relations,
                data => data
                    .Map(value => value.Origin, row => row.Origin)
                    .Map(value => value.Note, row => row.Note))
            .HasData(
                ScimGraph.OptionalRelations,
                data => data
                    .MapOptional(value => value.Origin, row => row.Origin)
                    .MapOptional(value => value.Note, row => row.Note))
            .HasData(ScimGraph.Note, data => data.Value(row => row.Note))
            .Costs(
                ScimGraph.Assignment,
                costs => costs
                    .Read(row => row.Cost ?? 0m)
                    .WriteTo(row => row.Cost))
            .Costs(
                ScimGraph.Adjustment,
                costs => costs
                    .Read(row => row.Adjustment)
                    .WriteTo(row => row.Adjustment));
    }

    public static void ConfigureRoutes(
        ModelBuilder model
    )
    {
        ConfigureRouteTables(model);
        ConfigureRouteScheduleTables(model);
        ConfigureRouteGraph(model);
    }

    private static void ConfigureRouteTables(
        ModelBuilder model
    )
    {
        model
            .Entity<RouteScope>()
            .ToTable("RouteScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<RouteNode>()
            .ToTable("RouteNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<RouteEdge>()
            .ToTable("RouteEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<RouteEdge>()
            .Property(row => row.Balance)
            .HasPrecision(28, 8);

        model
            .Entity<RouteEdge>()
            .Property(row => row.CalendarZone)
            .HasMaxLength(100);

        model
            .Entity<RouteEdge>()
            .Property(row => row.CalendarDay)
            .HasConversion<byte>();

        model
            .Entity<RouteEdge>()
            .Property(row => row.AvailabilityRule)
            .HasConversion<byte>();
    }

    private static void ConfigureRouteScheduleTables(
        ModelBuilder model
    )
    {
        model
            .Entity<EdgeWindow>()
            .ToTable("EdgeWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<EdgeWindow>()
            .Property(row => row.Enabled)
            .HasDefaultValue(true);

        model
            .Entity<DurationRow>()
            .ToTable("DurationSections")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<DurationRow>()
            .Property(row => row.Kind)
            .HasConversion<byte>();

        model
            .Entity<PeriodicRow>()
            .ToTable("PeriodicRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<RuleExclusion>()
            .ToTable("RuleExceptions")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<CalendarExclusion>()
            .ToTable("CalendarExceptions")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);
    }

    private static void ConfigureRouteGraph(
        ModelBuilder model
    )
    {
        model.HasGraph<RouteGraph>(graph =>
        {
            graph
                .HasIdentity("routes")
                .IsDirected()
                .IsMultigraph();

            graph.Time(time => time
                .UseInputConverter(new UtcDateTimeConverter())
                .RejectPrecisionLoss());

            graph.Instances<RouteScope>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<RouteNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id)
                .HasEntity(row => row)
                .Validity(time => time
                    .SingleInterval(row => row.OpenFromUtc, row => row.OpenUntilUtc)
                    .HasPresence(row => row.HasAvailability))
                .TransferRules(row => row.MinimumTransfer, row => row.MaximumWait));

            graph.Edges<RouteEdge>(edge =>
            {
                ConfigureRouteEdgeMapping(edge);
                ConfigureRouteEdgeValidity(edge);
            });
        });
    }

    private static void ConfigureRouteEdgeMapping(
        EdgeBuilder<RouteEdge> edge
    )
    {
        edge
            .HasGraphKey(row => row.GraphId)
            .HasEdgeKey(row => row.Id)
            .HasSource(row => row.FromId)
            .HasTarget(row => row.ToId)
            .Costs(
                RouteGraph.Fare,
                costs => costs
                    .Read(row => row.Fare)
                    .WriteTo(row => row.Fare))
            .Costs(
                RouteGraph.Balance,
                costs => costs
                    .Read(row => row.Balance)
                    .WriteTo(row => row.Balance))
            .Costs(RouteGraph.Hop, costs => costs.Constant(1L))
            .Durations(
                RouteGraph.Travel,
                duration => duration
                    .Read(row => row.FixedDuration)
                    .WriteTo(row => row.FixedDuration))
            .Durations(RouteGraph.Constant, duration => duration.Constant(TimeSpan.Zero))
            .Durations(
                RouteGraph.Profile,
                duration => duration
                    .RequireFifo()
                    .Segments<DurationRow>(row => row
                        .GraphOwnedRows()
                        .HasGraphKey(value => value.GraphId)
                        .HasEdgeKey(value => value.EdgeId)
                        .HasWindow(value => value.FromUtc, value => value.UntilUtc)
                        .HasKind(value => value.Kind)
                        .HasBaseDuration(value => value.BaseDuration)
                        .HasLinearOrigin(value => value.OriginUtc)
                        .HasLinearRate(value => value.ChangeTicks, value => value.ElapsedTicks)))
            .JourneyAvailabilityRule(row => row.AvailabilityRule)
            .HasData(
                RouteGraph.Schedule,
                data => data
                    .Map(value => value.TimeZoneId, row => row.CalendarZone)
                    .Map(value => value.Day, row => row.CalendarDay)
                    .Map(value => value.Start, row => row.LocalOpen)
                    .Map(value => value.End, row => row.LocalClose)
                    .SetConstant(row => row.CalendarEnabled, true));
    }

    private static void ConfigureRouteEdgeValidity(
        EdgeBuilder<RouteEdge> edge
    )
    {
        edge.Validity(time => time
            .MultipleIntervals()
            .Intervals<EdgeWindow>(window => window
                .GraphOwnedRows()
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.EdgeId)
                .HasWindow(row => row.FromUtc, row => row.UntilUtc))
            .Recurring<PeriodicRow>(rule => rule
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.EdgeId)
                .HasRuleKey(row => row.Id)
                .OnClearDeleteRow()
                .Read(row => new GraphRecurrence.UtcPeriodic(
                    new GraphTimeWindow(row.FirstFromUtc, row.FirstUntilUtc),
                    row.Period,
                    new GraphRecurrenceBounds(row.Count, row.UntilUtc, null)))
                .Exceptions<RuleExclusion>(window => window
                    .GraphOwnedRows()
                    .HasGraphKey(row => row.GraphId)
                    .HasRuleKey(row => row.RuleId)
                    .HasWindow(row => row.FromUtc, row => row.UntilUtc)))
            .Recurring<RouteEdge>(rule => rule
                .WhereSource(row => row.CalendarEnabled)
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Id)
                .HasRuleKey(row => row.Id)
                .OnClearSet(row => row.CalendarEnabled, false)
                .Read(row => new GraphRecurrence.Calendar(
                    new GraphCalendarPattern.Weekly(1, row.CalendarDay),
                    row.CalendarZone,
                    row.CalendarAnchorUtc,
                    new GraphCalendarWindow.LocalBoundaries(row.LocalOpen, row.LocalClose, 0, null),
                    new GraphClockResolution(GraphClockGap.SkipOccurrence, GraphClockFold.Earlier),
                    GraphGeneratedWindowPolicy.SkipOccurrence,
                    new GraphRecurrenceBounds(null, null, null)))
                .Exceptions<CalendarExclusion>(window => window
                    .GraphOwnedRows()
                    .HasGraphKey(row => row.GraphId)
                    .HasRuleKey(row => row.EdgeId)
                    .HasWindow(row => row.FromUtc, row => row.UntilUtc))));
    }

    public static void ConfigureShadow(
        ModelBuilder model
    )
    {
        model
            .Entity<ShadowNode>()
            .ToTable("ShadowNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<ShadowNode>()
            .Property<Guid>("GraphId");

        model
            .Entity<ShadowNode>()
            .Property<long>("_nodeCode")
            .HasColumnName("NodeCode")
            .UsePropertyAccessMode(PropertyAccessMode.Field);

        model
            .Entity<ShadowNode>()
            .Ignore(row => row.DebugCode);

        model.HasGraph<ShadowGraph>(graph =>
        {
            graph.IsUndirected();
            graph.Instances<BasicScope>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<ShadowNode>(node => node
                .HasGraphKey<Guid>("GraphId")
                .HasNodeKey<long>("_nodeCode"));

            graph.Edges<BasicEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));
        });
    }

    public static void ConfigureFixed(
        ModelBuilder model
    )
    {
        model
            .Entity<FixedNode>()
            .ToTable("FixedNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<FixedNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<FixedEdge>()
            .ToTable("FixedEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.FromId,
                row.ToId,
            });

        model.HasGraph<FixedGraph>(graph =>
        {
            graph
                .IsDirected()
                .FixedInstance(new FamilyId(Guid.Empty));

            graph.Nodes<FixedNode>(node => node
                .HasNodeKey(row => row.Id)
                .PrivateProofs(proof => proof
                    .Incarnation()
                    .ToTable("FixedNodeProofs")));

            graph.Edges<FixedEdge>(edge => edge
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));

            graph.PrivateInstanceProofs(proof => proof
                .Version()
                .ToTable("FixedInstanceProofs"));
        });
    }
}
