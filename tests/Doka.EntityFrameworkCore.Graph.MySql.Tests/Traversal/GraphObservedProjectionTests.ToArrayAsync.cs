namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphObservedProjectionTests
{
    /// <summary>Preserves complete FK tuples and distinct endpoint occurrences using real native collation.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ToArrayAsync_MappedEndpointOperands_EqualOrdinaryNavigationScalars(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        var definition = GraphModelMapping.Get(context.Model, typeof(ObservedGraph));
        var source = definition.Sources.Single(value => value.Metadata.ClrType == typeof(Relationship));
        var from = GraphWorksetDescriptor.ObservedLayout(definition, source, source.SourceKey!);
        var to = GraphWorksetDescriptor.ObservedLayout(definition, source, source.TargetKey!);
        var edge = Expression.Parameter(typeof(Relationship), "edge");
        var constructor = typeof(EndpointRead).GetConstructor(
                [typeof(long), typeof(long), typeof(long), typeof(string), typeof(string)])
            ?? throw new InvalidOperationException("The fixture scalar constructor is unavailable.");

        var body = Expression.New(
            constructor,
            Expression.Property(edge, nameof(Relationship.Id)),
            EndpointScalar(from, nameof(Principal.Code)),
            EndpointScalar(to, nameof(Principal.Code)),
            EndpointScalar(from, nameof(PrincipalBase.Tag)),
            EndpointScalar(to, nameof(PrincipalBase.Tag)));

        var query = MySqlGraphSourceQuery.Select<EndpointRead>(
            context
                .Set<Relationship>()
                .OrderBy(value => value.Id),
            Expression.Lambda(body, edge));

        using var observation = database.Probe.Observe();

        // Act
        var expected = await context
            .Set<Relationship>()
            .OrderBy(value => value.Id)
            .Select(value => new EndpointRead(
                value.Id,
                value.From.Code,
                value.To.Code,
                value.From.Tag,
                value.To.Tag))
            .ToArrayAsync(cancellationToken);

        var actual = await query.ToArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(s_expectedLong301L302L, expected.Select(value => value.Id));
        Assert.Equal(12L, expected[1].From);
        Assert.Equal(expected, actual);
        Assert.NotSame(from.Endpoint, to.Endpoint);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);

        Expression EndpointScalar(
            GraphObservedRelationLayout layout,
            string name
        )
        {
            var root = CarrierRoot(context, layout);
            var original = Expression.Parameter(layout.Source.Metadata.ClrType, "originalPrincipal");
            var carrier = Expression.Parameter(root.ElementType, "observedPrincipal");
            var predicate = GraphRelationalEndpointMembership.Match(layout.Endpoint, layout.Source, edge, original);
            root = MySqlGraphSourceQuery.Where(
                root,
                Expression.Lambda(
                    MySqlGraphSourceQuery.RemapObserved(layout, original, carrier, predicate),
                    carrier));

            var property = layout.Source.Metadata.FindProperty(name)
                ?? throw new InvalidOperationException("The actual principal scalar is unavailable.");

            var scalar = MySqlGraphSourceQuery.RemapObserved(
                layout,
                original,
                carrier,
                GraphRelationalProjection.Property(original, property));

            return MySqlGraphSourceQuery.First(root, Expression.Lambda(scalar, carrier));
        }
    }

    /// <summary>Keeps literal families and native canonical counts for distinct row occurrences.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ToArrayAsync_MappedCanonicalIdentity_RetainsLiteralsAndSameTypeOccurrences(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        var definition = GraphModelMapping.Get(context.Model, typeof(ObservedGraph));
        var layout = Layout(definition, typeof(Relationship));
        var alias = Layout(definition, typeof(AliasRelationship));
        var root = MySqlGraphSourceQuery.Ordered(
            CarrierRoot(context, layout),
            layout
                .PrimaryKey
                .Select(index => layout.Fields[index].Carrier)
                .ToArray());

        var original = Expression.Parameter(typeof(Principal), "sameName");
        var other = Expression.Parameter(typeof(Principal), "sameName");
        var row = Expression.Parameter(root.ElementType, "left");
        var right = Expression.Parameter(root.ElementType, "right");
        var predicate = GraphRelationalCanonicalIdentity.Equal(
            layout.Source.Key!,
            original,
            layout.Source.Key!,
            other);

        predicate = MySqlGraphSourceQuery.RemapObserved(layout, original, row, predicate);
        predicate = MySqlGraphSourceQuery.RemapObserved(layout, other, right, predicate);
        var matches = MySqlGraphSourceQuery.Where(root, Expression.Lambda(predicate, right));
        var count = Expression.Call(
            typeof(Queryable),
            nameof(Queryable.LongCount),
            [root.ElementType],
            matches.Expression);

        var reflected = typeof(Principal).GetProperty(nameof(PrincipalBase.StorageId))
            ?? throw new InvalidOperationException("The inherited fixture member is unavailable.");

        var declared = layout.Source.Metadata.FindProperty(nameof(PrincipalBase.StorageId))
                ?.PropertyInfo
            ?? throw new InvalidOperationException("The actual mapped fixture member is unavailable.");

        // WHY: The source expression reflects through the derived type, while EF owns the base declaration.
        Assert.Equal(typeof(Principal), reflected.ReflectedType);
        Assert.Equal(typeof(PrincipalBase), declared.ReflectedType);
        Assert.Equal(declared.DeclaringType, reflected.DeclaringType);
        Assert.False(declared.Equals(reflected));
        Assert.True(declared.HasSameMetadataDefinitionAs(reflected));
        var storage = MySqlGraphSourceQuery.RemapObserved(
            layout,
            original,
            row,
            Expression.Property(original, nameof(PrincipalBase.StorageId)));

        var constructor = typeof(ClaimCount).GetConstructor([typeof(long), typeof(long)])
            ?? throw new InvalidOperationException("The fixture count constructor is unavailable.");

        var query = MySqlGraphSourceQuery.Select<ClaimCount>(
            root,
            Expression.Lambda(Expression.New(constructor, storage, count), row));

        var literalMatches = CrossFamilyCount(context, layout, alias);

        // Act
        var expected = await context
            .Set<Principal>()
            .Where(value => value.GraphId == 7)
            .OrderBy(value => value.StorageId)
            .Select(value => new ClaimCount(
                value.StorageId,

                // WHY: The EF expression is fully materialized by the awaited ToArrayAsync before this context is
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                context
                    .Set<Principal>()
                    .LongCount(candidate => candidate.GraphId == 7
                        && candidate.Code == value.Code
                        && candidate.Tag == value.Tag)))
            .ToArrayAsync(cancellationToken);

        var actual = await query.ToArrayAsync(cancellationToken);
        var differentFamily = await literalMatches.ToArrayAsync(cancellationToken);
        var nativeScalarMatches = await context
            .Set<Principal>()
            .LongCountAsync(
                value =>
                    context
                        .Set<AliasPrincipal>()
                        .Any(candidate => value.Code == candidate.DecodedCode
                            && value.Tag == candidate.Tag),
                cancellationToken);

        // Assert
        Assert.Equal(new[] { new ClaimCount(101, 2), new ClaimCount(102, 2), new ClaimCount(103, 1) }, expected);
        Assert.Equal(expected, actual);
        Assert.Equal(2L, nativeScalarMatches);
        Assert.Equal(s_expectedLong0L0L0L, differentFamily);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Preserves distinct model converters on a shared physical column.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ToArrayAsync_SharedColumnScalars_KeepDistinctConvertersAndNullableInheritedFields(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        var definition = GraphModelMapping.Get(context.Model, typeof(ObservedGraph));
        var layout = Layout(definition, typeof(Relationship));
        var alias = Layout(definition, typeof(AliasRelationship));
        var first = Scalar(context, layout, nameof(Principal.Code));
        var second = Scalar(context, alias, nameof(AliasPrincipal.DecodedCode));
        var mapped = layout.Fields.Single(field => field.Origin.Name == nameof(Principal.Code));

        // Act
        var expected = await context
            .Set<Principal>()
            .OrderBy(value => value.StorageId)
            .Select(value => value.Code)
            .ToArrayAsync(cancellationToken);

        var expectedAlias = await context
            .Set<AliasPrincipal>()
            .Select(value => value.DecodedCode)
            .ToArrayAsync(cancellationToken);

        var actual = await first.ToArrayAsync(cancellationToken);
        var actualAlias = await second.ToArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(typeof(long?), mapped.Carrier.ClrType);
        Assert.Equal(
            typeof(PrincipalBase),
            layout.Source.Metadata.FindPrimaryKey()!.Properties[0].DeclaringType.ClrType);

        Assert.Equal(s_expectedLong11L11L12L, expected);
        Assert.Equal(s_expectedLong1011L, expectedAlias);
        Assert.Equal(expected, actual);
        Assert.Equal(expectedAlias, actualAlias);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
