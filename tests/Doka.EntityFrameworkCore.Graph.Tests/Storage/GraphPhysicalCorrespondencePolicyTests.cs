namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks shared physical correspondence without losing qualified metadata selection.</summary>
public sealed class GraphPhysicalCorrespondencePolicyTests
{
    /// <summary>Equal metadata never evaluates the provider-specific table selector.</summary>
    [Fact]
    public void Correspondence_SameMetadata_DoesNotInspectProviderTables()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure<long>(model));
        var source = Source<long>(context);
        var selections = 0;

        StoreObjectIdentifier[] UnexpectedSelection(
            IEntityType _
        )
        {
            selections++;
            throw new InvalidOperationException("Same-metadata correspondence must not enumerate provider tables.");
        }

        // Act
        var actual = GraphRelationalPhysicalIdentity.Correspondence(source, source, UnexpectedSelection);

        // Assert
        Assert.Equal(0, selections);
        var pair = Assert.Single(
            Assert.IsType<IReadOnlyList<(IProperty First, IProperty Second)>>(actual, exactMatch: false));

        Assert.Same(source.Metadata.FindPrimaryKey()!.Properties[0], pair.First);
        Assert.Same(pair.First, pair.Second);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Distinct metadata retains actual provider-selected tables and original property identities.</summary>
    [Fact]
    public void Correspondence_CrossModelAlias_UsesBothQualifiedTableSelections()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var first = fixture.Create(model => Configure<long>(model));
        using var second = fixture.Create(model => Configure<long>(model));
        var left = Source<long>(first);
        var right = Source<long>(second);
        var selected = new List<IEntityType>();

        StoreObjectIdentifier[] Select(
            IEntityType metadata
        )
        {
            selected.Add(metadata);

            return [StoreObjectIdentifier.Table(metadata.GetTableName()!, metadata.GetSchema())];
        }

        // Act
        var actual = GraphRelationalPhysicalIdentity.Correspondence(left, right, Select);

        // Assert
        Assert.NotSame(left.Metadata, right.Metadata);
        Assert.Equal<IEntityType>([left.Metadata, right.Metadata], selected);
        var pair = Assert.Single(
            Assert.IsType<IReadOnlyList<(IProperty First, IProperty Second)>>(actual, exactMatch: false));

        Assert.Same(left.Metadata.FindPrimaryKey()!.Properties[0], pair.First);
        Assert.Same(right.Metadata.FindPrimaryKey()!.Properties[0], pair.Second);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Different native tables have no correspondence rather than a fabricated shared key.</summary>
    [Fact]
    public void Correspondence_DifferentTables_HaveNoPhysicalCorrespondence()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var first = fixture.Create(model => Configure<long>(model));
        using var second = fixture.Create(model => Configure<long>(model, table: "OtherPhysicalRows"));
        var left = Source<long>(first);
        var right = Source<long>(second);

        // Act
        var actual = GraphRelationalPhysicalIdentity.Correspondence(left, right, Tables);

        // Assert
        Assert.Null(actual);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Multiple physical tables cannot certify one complete cross-source alias.</summary>
    [Fact]
    public void Correspondence_MultipleSelectedTables_RejectPhysicalCorrespondence()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var first = fixture.Create(model => Configure<long>(model));
        using var second = fixture.Create(model => Configure<long>(model));
        var left = Source<long>(first);
        var right = Source<long>(second);

        static StoreObjectIdentifier[] AmbiguousTables(
            IEntityType metadata
        ) =>
        [
            StoreObjectIdentifier.Table(metadata.GetTableName()!, metadata.GetSchema()),
            StoreObjectIdentifier.Table("UnrelatedPhysicalRows", metadata.GetSchema()),
        ];

        // Act
        var failure = Record.Exception(() =>
            GraphRelationalPhysicalIdentity.Correspondence(left, right, AmbiguousTables));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.QualificationUndetermined,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Every primary coordinate must have one counterpart.</summary>
    [Fact]
    public void Correspondence_DifferentPrimary_CoordinateCountsRejectPhysicalCorrespondence()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var first = fixture.Create(model => Configure<long>(model));
        using var second = fixture.Create(model => Configure<long>(model, composite: true));
        var left = Source<long>(first);
        var right = Source<long>(second);

        // Act
        var failure = Record.Exception(() => GraphRelationalPhysicalIdentity.Correspondence(left, right, Tables));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.QualificationUndetermined,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Equal native names do not conceal different CLR primary coordinate types.</summary>
    [Fact]
    public void Correspondence_DifferentClr_CoordinateTypesRejectPhysicalCorrespondence()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var first = fixture.Create(model => Configure<long>(model));
        using var second = fixture.Create(model => Configure<int>(model));
        var left = Source<long>(first);
        var right = Source<int>(second);

        // Act
        var failure = Record.Exception(() => GraphRelationalPhysicalIdentity.Correspondence(left, right, Tables));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.QualificationUndetermined,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>A primary column is matched by its actual mapped name, not its CLR property name.</summary>
    [Fact]
    public void Correspondence_MissingNativeColumnCounterpart_RejectsPhysicalCorrespondence()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var first = fixture.Create(model => Configure<long>(model));
        using var second = fixture.Create(model => Configure<long>(model, column: "DifferentId"));
        var left = Source<long>(first);
        var right = Source<long>(second);

        // Act
        var failure = Record.Exception(() => GraphRelationalPhysicalIdentity.Correspondence(left, right, Tables));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.QualificationUndetermined,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static StoreObjectIdentifier[] Tables(
        IEntityType metadata
    ) => [StoreObjectIdentifier.Table(metadata.GetTableName()!, metadata.GetSchema())];

    private static GraphSourceDescriptor Source<TKey>(
        MappingContext context
    )
        where TKey : struct => new(
        "correspondence",
        context.Model.FindEntityType(typeof(Locator<TKey>))!,
        GraphSourceKind.Node,
        false,
        null,
        null,
        null,
        null,
        null,
        null,
        [],
        [],
        null,
        []);

    private static void Configure<TKey>(
        ModelBuilder model,
        string table = "PhysicalRows",
        string column = "Id",
        bool composite = false
    )
        where TKey : struct
    {
        var entity = model
            .Entity<Locator<TKey>>()
            .ToTable(table);

        entity
            .Property(row => row.Id)
            .HasColumnName(column)
            .ValueGeneratedNever();

        if (composite)
        {
            entity.HasKey(row => new
            {
                row.Id,
                row.Extra,
            });
        }
        else
        {
            entity.HasKey(row => row.Id);
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class Locator<TKey>
        where TKey : struct
    {
        public TKey Id { get; set; }

        public long Extra { get; set; }
    }
}
