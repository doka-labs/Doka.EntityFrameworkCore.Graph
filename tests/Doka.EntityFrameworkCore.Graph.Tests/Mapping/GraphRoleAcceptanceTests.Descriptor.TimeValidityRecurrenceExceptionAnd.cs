namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphRoleAcceptanceTests
{
    [Fact]
    public void Descriptor_TimeValidityRecurrenceExceptionAnd_TransferFormsSurviveRuntimeFinalization()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create();

        // Act
        var descriptor = OfflineModelFixture.Descriptor<RouteGraph>(context);
        var node = OfflineModelFixture.Source<RouteNode>(descriptor);
        var periodic = OfflineModelFixture.Source<PeriodicRow>(descriptor);
        var calendar = OfflineModelFixture.Source<RouteEdge>(descriptor, GraphSourceKind.Recurrence);
        var exception = OfflineModelFixture.Source<RuleExclusion>(descriptor);
        var read = (Expression<Func<PeriodicRow, GraphRecurrence>>)periodic.Roles
            .Single(role => role.Kind == GraphRoleKind.RecurrenceRead)
            .Expression!;

        var rule = read
            .Compile()(
                new PeriodicRow
                {
                    Period = TimeSpan.FromHours(2),
                    Count = 3,
                });

        // Assert
        Assert.NotNull(descriptor.TimePolicy);
        Assert.Equal(GraphTimePrecision.Microseconds, descriptor.TimePolicy.Precision);
        Assert.Equal(GraphTimePrecisionLoss.Reject, descriptor.TimePolicy.PrecisionLoss);
        Assert.NotNull(descriptor.TimeConverter);
        Assert.False(descriptor.HasOpaqueTimeConverter);
        Assert.Contains(
            node.Roles,
            role => role.Kind == GraphRoleKind.ValidityPresence
                && role.Properties.Single()
                    .Name
                == "HasAvailability");

        Assert.Contains(node.Roles, role => role.Kind == GraphRoleKind.MinimumTransfer);
        Assert.Contains(node.Roles, role => role.Kind == GraphRoleKind.MaximumWait);
        Assert.Equal(
            3,
            Assert.IsType<GraphRecurrence.UtcPeriodic>(rule)
                .Bounds.OccurrenceCount);

        Assert.True(
            periodic
                .Roles
                .Single(role => role.Kind == GraphRoleKind.RecurrenceClear)
                .Flags
                .HasFlag(GraphRoleFlags.DeleteOnClear));

        Assert.Equal(
            false,
            calendar.Roles.Single(role => role.Kind == GraphRoleKind.RecurrenceClear)
                .Constant!.Value);

        Assert.Contains(calendar.Roles, role => role.Kind == GraphRoleKind.SourceFilter);
        Assert.Equal(periodic.Path, exception.OwnerPath);
        Assert.Equal(
            s_namesRuleId,
            exception
                .Roles
                .Single(role => role.Kind == GraphRoleKind.WindowRuleOwner)
                .Properties
                .Select(value => value.Name));

        Assert.Equal(
            "datetime(6)",
            exception.Metadata
                .FindProperty("FromUtc")!
                .GetColumnType());

        Assert.IsType<UtcDateTimeConverter>(
            exception.Metadata
                .FindProperty("FromUtc")!
                .GetTypeMapping()
                .Converter);

        Assert.IsType<DurationTicksConverter>(
            context.Model
                .FindEntityType(typeof(RouteEdge))!
                .FindProperty("FixedDuration")!
                .GetTypeMapping()
                .Converter);
    }

    [Fact]
    public void Descriptor_ShadowFieldAndPrivateFixedProofRoles_KeepNativeAddresses()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create();

        // Act
        var shadow = OfflineModelFixture.Descriptor<ShadowGraph>(context);
        var node = OfflineModelFixture.Source<ShadowNode>(shadow);
        var fixedGraph = OfflineModelFixture.Descriptor<FixedGraph>(context);
        var facts = fixedGraph.NativeFacts!;
        var nodeProof = context
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "FixedNodeProofs");

        var instanceProof = context
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "FixedInstanceProofs");

        // Assert
        Assert.True(
            node.GraphKey!.Properties.Single()
                .IsShadow);

        Assert.True(
            node.Key!.Properties.Single()
                .IsField);

        Assert.Equal(
            "_nodeCode",
            node.Key.Properties.Single()
                .Name);

        Assert.Null(node.Metadata.FindProperty("NodeCdoe"));
        Assert.Equal("FixedInstanceProofs", fixedGraph.PrivateInstanceProofs!.TableName);
        Assert.Equal(
            "FixedNodeProofs",
            OfflineModelFixture.Source<FixedNode>(fixedGraph)
                .PrivateProofs!.TableName);

        Assert.Equal(typeof(Guid), facts.FixedInstanceKey!.ProviderClrType);
        Assert.IsType<FamilyIdConverter>(facts.FixedInstanceKey.Converter);
        Assert.Equal(
            s_namesGraphAddress0OwnerAddress0,
            nodeProof
                .FindPrimaryKey()!
                .Properties
                .Select(property => property.Name));

        Assert.Equal(
            s_namesGraphAddress0,
            instanceProof
                .FindPrimaryKey()!
                .Properties
                .Select(property => property.Name));

        Assert.IsType<FamilyIdConverter>(
            nodeProof
                .FindProperty("GraphAddress0")!
                .GetTypeMapping()
                .Converter);

        Assert.Equal(typeof(long), nodeProof.FindProperty("OwnerAddress0")!.ClrType);
        Assert.Equal(ValueGenerated.Never, instanceProof.FindProperty("PrivateVersion")!.ValueGenerated);
        Assert.Null(
            instanceProof
                .FindProperty("PrivateVersion")!
                .GetDefaultValueSql());

        Assert.Contains(
            facts.Properties,
            property => property is { TableName: "FixedNodeProofs", PropertyName: "GraphAddress0" }
                && property.ProviderClrType == typeof(Guid));

        Assert.Contains(
            shadow.IntegrityObligations,
            obligation =>
                obligation == GraphSchemaIntegrityObligation.UndirectedSimpleIdentity);
    }
}
