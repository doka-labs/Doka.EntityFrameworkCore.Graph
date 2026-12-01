namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphLiteralKeyComponentTests
{
    [Fact]
    public void Descriptor_ReorderedLiteralComponents_DoNotExecuteKeyOrPartsConstructorBodiesDuringModelBinding()
    {
        // Arrange
        ConstructorKey.Calls = 0;
        ConstructorParts.Calls = 0;
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            model
                .Entity<LiteralUser>()
                .ToTable("ConstructorUsers")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            var shape = GraphKey.Components(
                (ConstructorKey key) => new ConstructorParts(key.Id, key.Kind),
                parts => new ConstructorKey(parts.Kind, parts.Id));

            model.HasGraph<ConstructorGraph>(graph =>
            {
                graph
                    .IsDirected()
                    .FixedInstance(1L);

                graph.HostNodes<LiteralUser>(row => row.HasNodeKey(
                    shape,
                    value => new ConstructorParts(value.Id, 0)));
            });
        });

        // Act
        var descriptor = OfflineModelFixture.Descriptor<ConstructorGraph>(context);
        var key = descriptor.Sources.Single()
            .Key!;

        var keyCalls = ConstructorKey.Calls;
        var partsCalls = ConstructorParts.Calls;

        // Assert
        Assert.Equal(0, keyCalls);
        Assert.Equal(0, partsCalls);
        Assert.Equal(
            s_indices0,
            key
                .Components
                .Where(component => component.Property is not null)
                .Select(component => component.Index));

        Assert.Equal("Id", Assert.Single(key.Components[0].Path));
        Assert.Equal("Kind", Assert.Single(key.Components[1].Path));
        Assert.Equal((byte)0, key.Components[1].Literal!.Value);
        Assert.Null(context.Model.FindEntityType(typeof(LiteralUser))!.FindProperty("Kind"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Descriptor_EnumLiterals_UseNativeScalarFactsAndFullPrivateProofAddresses(
        bool adjacency
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            model
                .Entity<LiteralUser>()
                .ToTable("EnumUsers")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            var shape = GraphKey.Components(
                (EnumKey key) => new
                {
                    key.Kind,
                    key.Id,
                },
                parts => new EnumKey(parts.Kind, parts.Id));

            model.HasGraph<EnumGraph>(graph =>
            {
                graph
                    .IsDirected()
                    .FixedInstance(1L);

                graph.HostNodes<LiteralUser>(row => row
                    .HasNodeKey(
                        shape,
                        value => new
                        {
                            Kind = LiteralKind.User,
                            value.Id,
                        })
                    .PrivateProofs(proof => proof
                        .Version()
                        .ToTable("EnumProof")));

                if (adjacency)
                {
                    graph.Adjacency(storage => storage.ToTables("EnumAdj"));
                }
            });
        });

        // Act
        var descriptor = OfflineModelFixture.Descriptor<EnumGraph>(context);
        var key = descriptor.Sources.Single()
            .Key!;

        var id = new Guid("00000000-0000-0000-0000-000000000042");
        var value = ((Func<LiteralUser, EnumKey>)key.Read!.Compile())(new LiteralUser { Id = id });
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var proof = design.FindEntityType(
            GraphConstraintReconciler.ProofEntityName(
                descriptor.Identity,
                descriptor.Sources.Single()
                    .Path))!;

        // Assert
        Assert.Equal(new EnumKey(LiteralKind.User, id), value);
        Assert.Equal(typeof(byte), key.Components[0].NativeValue!.ProviderClrType);
        Assert.Equal(
            s_indices1,
            key
                .Components
                .Where(component => component.Property is not null)
                .Select(component => component.Index));

        Assert.Equal(
            s_namesGraphAddress0OwnerAddress0OwnerAddress1,
            proof.FindPrimaryKey()!.Properties.Select(property => property.Name));

        Assert.Equal(typeof(LiteralKind), proof.FindProperty("OwnerAddress0")!.ClrType);
        Assert.Contains(
            proof.GetCheckConstraints(),
            check =>
                check.Sql.Contains("OwnerAddress0", StringComparison.Ordinal)
                && check.Sql.Contains(" = 0", StringComparison.Ordinal));

        Assert.Null(context.Model.FindEntityType(typeof(LiteralUser))!.FindProperty("Kind"));
        Assert.Equal(adjacency, descriptor.Adjacency is not null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Descriptor_LiteralAndExistingMemberOrShadowComponents_PreserveCanonicalPositions(
        bool shadow
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, shadow: shadow));

        // Act
        var descriptor = OfflineModelFixture.Descriptor<LiteralGraph>(context);
        var user = descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(LiteralUser));
        var group = descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(LiteralGroup));
        var endpoint = descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(LiteralUserGroup));
        var key = user.Key!;
        var manifest = (string)context.Model.FindAnnotation(GraphManifest.AnnotationName)!.Value!;
        using var document = JsonDocument.Parse(manifest);

        // Assert
        Assert.Equal(2, key.Components.Count);
        Assert.Equal(s_namesKind, key.Components[0].Path);
        Assert.Equal((byte)0, key.Components[0].Literal!.Value);
        Assert.Equal((byte)1, group.Key!.Components[0].Literal!.Value);
        Assert.Null(key.Components[0].Property);
        var property = Assert.Single(key.Properties);
        Assert.Equal(
            s_indices1,
            key
                .Components
                .Where(component => component.Property is not null)
                .Select(component => component.Index));

        Assert.Equal(
            shadow
                ? "PublicId"
                : "Id",
            property.Name);

        Assert.Null(user.Metadata.FindProperty("Kind"));
        Assert.Null(group.Metadata.FindProperty("Kind"));
        Assert.Equal(GraphEndpointBindingKind.PrincipalJoin, endpoint.SourceKey!.BindingKind);
        Assert.Equal((byte)0, endpoint.SourceKey.Components[0].Literal!.Value);
        Assert.Equal(
            GraphManifest.Version,
            document
                .RootElement[0]
                .GetInt32());

        Assert.Equal(
            18,
            document
                .RootElement[1][0]
                .GetArrayLength());

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
