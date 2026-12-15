namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateProofSharedCoordinateTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Executes every coalesced use through the genuine sealed owner-page scalar projection.</summary>
    [Theory]
    [MemberData(nameof(AgreementCases))]
    public async Task InspectAsync_NativeAddressAgreement_RejectsAFirstPrincipalOnlyReverse(
        string target,
        string scenario
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        Action<ModelBuilder> configure = scenario switch
        {
            "complete" => Configure,
            "missing" => ConfigureMissing,
            "ambiguous" => ConfigureAmbiguous,
            "graph-filtered" => ConfigureGraphFiltered,
            _ => throw new InvalidOperationException("The address agreement scenario is unknown."),
        };

        await using var database = await _servers.CreateDatabaseAsync(
            target,
            configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, cancellationToken);

        if (scenario == "ambiguous")
        {
            await MaintenanceFixture.ExecuteAsync(
                context,
                "UPDATE `SharedProofNodes` SET `Id`=2 WHERE `Id`=3",
                cancellationToken);
        }

        Assert.Equal(
            scenario == "ambiguous"
                ? 2L
                : 1L,
            await MaintenanceFixture.ScalarAsync(
                context,
                "SELECT COUNT(*) FROM `SharedProofNodes` WHERE `Id`=2",
                cancellationToken));

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var definition = GraphBinding.Create(context, typeof(SharedProofGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 2048 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            definition,
            execution,
            boundary,
            cancellationToken);

        var source = definition.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        _ = definition.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Node);
        var binding = GraphPrivateProofSchema.Bind(definition.Descriptor, source);
        bool forward;
        bool reverse;
        EdgeKind? kind;
        long[] claims;
        using var observation = database.Probe.Observe();

        // Act
        using (var scope = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            definition,
            7L,
            GraphPrivateProofSchema.RequiredSources(definition.Descriptor),
            null,
            cancellationToken,
            [binding]))
        using (var features = new MySqlGraphFeatureSource(scope))
        using (var owners = features.Open(source))
        using (var page = await owners.ReadAsync(1, cancellationToken)
            ?? throw new InvalidOperationException("The actual shared-coordinate owner is absent."))
        {
            await using var populations = new MySqlGraphObservedRelations(scope);
            var sourcePurpose = scope.CanonicalPrincipal(source, source.SourceKey!);
            Assert.Throws<GraphMutationRejectedException>(() => populations.Require(sourcePurpose));
            var from = await populations.GetAsync(sourcePurpose, cancellationToken);
            var to = await populations.GetAsync(scope.CanonicalPrincipal(source, source.TargetKey!), cancellationToken);

            MySqlGraphObservedRelation Principal(
                GraphSourceDescriptor dependent,
                GraphKeyDescriptor endpoint
            )
            {
                Assert.Same(source, dependent);

                return true switch
                {
                    _ when ReferenceEquals(endpoint, source.SourceKey) => from,
                    _ when ReferenceEquals(endpoint, source.TargetKey) => to,
                    _ => throw new InvalidOperationException("The address selected another endpoint purpose."),
                };
            }

            Assert.Same(from, populations.Require(sourcePurpose));
            var projection = MySqlGraphPrivateProofAddressAgreement.CreateObserved(
                definition.Descriptor,
                source,
                binding,
                GraphInstanceKey.Of(7L),
                Principal);

            await page.EnsureNativeRelationAsync(cancellationToken);
            using var inputs = MySqlGraphObservedRelation.ObservedQueryInputs.FromOwner(
                frame,
                definition,
                page.NativeRelation,
                [from, to]);

            using var values = await features.ProjectObservedScalarsAsync(
                page,
                projection.Row,
                projection.Reads,
                inputs,
                cancellationToken);

            var actual = Assert.Single(values.Rows);
            forward = Assert.IsType<bool>(actual[projection.Forward]);
            reverse = Assert.IsType<bool>(actual[projection.Reverse!.Value]);
            kind = (EdgeKind?)actual[projection.Kind!.Value];
            var addressClaims = projection
                .Claims
                .Where(claim => !claim.CanonicalInput)
                .ToArray();

            claims = addressClaims
                .Select(claim => Assert.IsType<long>(actual[claim.Read]))

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();

            Assert.Equal(s_expectedBoolFalseFalseTrueTrue, addressClaims.Select(claim => claim.Reversed));
            var inputClaims = projection
                .Claims
                .Where(claim => claim.CanonicalInput)
                .ToArray();

            Assert.Equal(2, inputClaims.Length);
            Assert.Equal(
                scenario == "missing"
                    ? new long[] { 0, 1 }
                    : new long[] { 1, 1 },
                inputClaims.Select(claim => Assert.IsType<long>(actual[claim.Read])));

            using var stored = scope.OpenProofSource(binding);
            using var domains = await MySqlGraphPrivateProofDomains.OpenAsync(
                scope,
                binding,
                stored.Columns,
                cancellationToken);

            using (var point = await MySqlGraphPrivateProofOwnerRead.OpenObservedAsync(
                scope,
                features,
                stored,
                domains,
                page,
                0,
                forward,
                reverse,
                Principal,
                cancellationToken))
            using (var answer = await stored.ReadGroupsAsync([point.Group], cancellationToken))
            {
                Assert.NotNull(answer);
                Assert.Equal(1, answer.Count);
                Assert.True(answer.Matches(0, 0));
            }

            using (var proofs = stored.OpenCursor())
            using (var proofPage = await proofs.ReadAsync(4, cancellationToken)
                ?? throw new InvalidOperationException("The actual private rows are absent."))
            {
                Assert.Equal(2, proofPage.Count);
                var ownerCoordinate = binding.Address.Single(property => property.Name == "OwnerAddress0");

                for (var proofOrdinal = 0; proofOrdinal < proofPage.Count; proofOrdinal++)
                {
                    var forwardPresent = await MySqlGraphPrivateProofMembership.ExistsObservedAsync(
                        scope,
                        binding,
                        domains,
                        proofPage,
                        proofOrdinal,
                        false,
                        null,
                        Principal,
                        cancellationToken);

                    var reversePresent = await MySqlGraphPrivateProofMembership.ExistsObservedAsync(
                        scope,
                        binding,
                        domains,
                        proofPage,
                        proofOrdinal,
                        true,
                        null,
                        Principal,
                        cancellationToken);

                    Assert.Equal(
                        Assert.IsType<int>(proofPage.Value(proofOrdinal, ownerCoordinate)) == 10,
                        forwardPresent);

                    Assert.False(reversePresent);
                }
            }

            foreach (var claim in addressClaims.Where(claim => claim.Reversed))
            {
                var selected = GraphPrivateProofSchema.Project(binding, claim.Coordinate, claim.Use, true);
                var retained = execution.RetainedRecords;
                var commands = database.Probe.Commands.Count;
                using var canceled = new CancellationTokenSource();
                await canceled.CancelAsync();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => MySqlGraphPrivateProofPrincipalRead
                    .OpenObservedAsync(
                        scope,
                        features,
                        binding,
                        page,
                        0,
                        claim.Coordinate,
                        claim.Use,
                        true,
                        (_, _) => throw new InvalidOperationException(
                            "A canceled principal read consulted a principal query."),
                        canceled.Token)
                    .AsTask());

                Assert.Equal(retained, execution.RetainedRecords);
                Assert.Equal(commands, database.Probe.Commands.Count);
                var reader = await MySqlGraphPrivateProofPrincipalRead.OpenObservedAsync(
                    scope,
                    features,
                    binding,
                    page,
                    0,
                    claim.Coordinate,
                    claim.Use,
                    true,
                    Principal,
                    cancellationToken);

                MySqlGraphPhysicalSource.ProviderOperand operand;

                try
                {
                    Assert.Equal((int)Math.Min(2L, (long)actual[claim.Read]!), reader.Count);

                    if (reader.Count != 1)
                    {
                        Assert.Throws<GraphMutationRejectedException>(reader.Operand);

                        continue;
                    }

                    operand = reader.Operand();
                    Assert.Same(selected.Property, operand.Property);
                    Assert.False(operand.IsNull(frame));
                    var parameter = operand.Parameter(operand.Property, "observedPrincipal");
                    await using var command = context
                        .Database
                        .GetDbConnection()
                        .CreateCommand();

                    command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();
                    command.CommandText = "SELECT @observedPrincipal";
                    command.Parameters.Add(MySqlGraphCommand.BindNativeParameter(command, parameter));
                    await using var native = await command.ExecuteReaderAsync(cancellationToken);
                    Assert.True(await native.ReadAsync(cancellationToken));
                    Assert.Equal(
                        operand.Property.Name == nameof(SharedProofNode.AltA)
                            ? 30
                            : 20,
                        native.GetInt32(0));

                    Assert.False(await native.ReadAsync(cancellationToken));
                }
                finally
                {
                    reader.Dispose();
                }

                var commandsAfterRelease = database.Probe.Commands.Count;
                Assert.Throws<ObjectDisposedException>(() => _ = reader.Count);
                Assert.Throws<ObjectDisposedException>(reader.Operand);

                Assert.Throws<ObjectDisposedException>(() => operand.IsNull(frame));

                Assert.Equal(commandsAfterRelease, database.Probe.Commands.Count);
            }
        }

        await frame.CompleteAsync(cancellationToken);
        var storedNodes = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `SharedProofNodes`",
            cancellationToken);

        var storedProofs = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `SharedProofStorage`",
            cancellationToken);

        // Assert
        Assert.True(forward);
        Assert.False(reverse);
        Assert.Equal(EdgeKind.Undirected, kind);
        var expected = scenario switch
        {
            "missing" => new long[] { 1, 0, 0, 1 },
            "ambiguous" => [1, 1, 2, 1],
            _ => [1, 1, 1, 1],
        };

        Assert.Equal(expected, claims);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => s_expectedStringSharedProofNodesSharedProofEdgesSharedProofStorage.Any(table
                => command.Sql.StartsWith($$"""INSERT INTO `{{table}}`""", StringComparison.Ordinal)
                || command.Sql.StartsWith($$"""UPDATE `{{table}}`""", StringComparison.Ordinal)
                || command.Sql.StartsWith($$"""DELETE FROM `{{table}}`""", StringComparison.Ordinal)));

        Assert.Equal(3L, storedNodes);
        Assert.Equal(2L, storedProofs);

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.True(boundary.EffectsMayHaveDispatched);
    }
}
