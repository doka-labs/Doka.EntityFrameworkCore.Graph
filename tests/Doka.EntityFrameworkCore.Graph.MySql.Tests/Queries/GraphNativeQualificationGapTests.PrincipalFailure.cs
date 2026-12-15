namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeQualificationGapTests
{
    /// <summary>Identifies three distinct failures of an actual physical principal relationship.</summary>
    public enum PrincipalFailure
    {
        /// <summary>The physical principal does not exist.</summary>
        Missing,

        /// <summary>The physical principal belongs to another graph scope.</summary>
        WrongScope,

        /// <summary>The physical principal is excluded by this graph's source predicate.</summary>
        NonParticipating,
    }

    /// <summary>Gets each principal failure on every selected native target.</summary>
    public static TheoryData<string, PrincipalFailure> PrincipalCases
    {
        get
        {
            var cases = new TheoryData<string, PrincipalFailure>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, PrincipalFailure.Missing);
                cases.Add(target.Alias, PrincipalFailure.WrongScope);
                cases.Add(target.Alias, PrincipalFailure.NonParticipating);
            }

            return cases;
        }
    }

    /// <summary>Gets permitted, EF-hidden, data-denied and differently scoped projected middle nodes.</summary>
    public static TheoryData<string, long, bool> ProjectionCases
    {
        get
        {
            var cases = new TheoryData<string, long, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, 2, true);
                cases.Add(target.Alias, 3, false);
                cases.Add(target.Alias, 4, false);
                cases.Add(target.Alias, 5, false);
                cases.Add(target.Alias, 6, false);
            }

            return cases;
        }
    }

    private static QualificationContext CreateContext(
        NativeDatabase database
    )
    {
        var builder = new DbContextOptionsBuilder<QualificationContext>();
        database.ConfigureOptions(builder, pooling: false, reset: true);

        return new QualificationContext(builder.Options);
    }

    private static async Task<PrincipalFacts> SeedJoinedAsync(
        QualificationContext context,
        PrincipalFailure failure,
        CancellationToken cancellationToken
    )
    {
        await context.Database.EnsureCreatedAsync(cancellationToken);
        AddPrincipals(context, failure);
        await context.SaveChangesAsync(cancellationToken);
        await context.Database.OpenConnectionAsync(cancellationToken);

        // WHY: Preserve actual EF/scoped native FKs while deliberately creating old corrupt host data.
        // Checks are restored before every Graph read, on this independently owned fixture connection.
        await context.Database.ExecuteSqlRawAsync("SET SESSION foreign_key_checks = 0", cancellationToken);

        try
        {
            await using var insert = context
                .Database
                .GetDbConnection()
                .CreateCommand();

            insert.CommandText = """
            INSERT INTO `GapJoinedEdges` (`StorageId`,`GraphId`,`FromStorageId`,`ToStorageId`)
            VALUES (@id,@graph,@source,@target)
            """;

            AddLongParameter(insert, "id", 1);
            AddLongParameter(insert, "graph", 7);
            AddLongParameter(insert, "source", 101);
            AddLongParameter(insert, "target", 909);
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }
        finally
        {
            await context.Database.ExecuteSqlRawAsync("SET SESSION foreign_key_checks = 1", CancellationToken.None);
        }

        context.ChangeTracker.Clear();
        var physical = await context
            .Set<JoinedPrincipal>()
            .Where(row => row.StorageId == 909)
            .Select(row => new
            {
                row.GraphId,
                row.Participates,
            })
            .SingleOrDefaultAsync(cancellationToken);

        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = """
        SELECT COUNT(*) FROM information_schema.REFERENTIAL_CONSTRAINTS
        WHERE CONSTRAINT_SCHEMA = DATABASE() AND TABLE_NAME = @table
        """;

        var parameter = command.CreateParameter();
        parameter.ParameterName = "table";
        parameter.DbType = DbType.String;
        parameter.Value = "GapJoinedEdges";
        command.Parameters.Add(parameter);
        var nativeForeignKeys = Convert.ToInt64(
            await command.ExecuteScalarAsync(cancellationToken),
            CultureInfo.InvariantCulture);

        return new PrincipalFacts(physical is not null, physical?.GraphId, physical?.Participates, nativeForeignKeys);
    }

    private static void AddPrincipals(
        QualificationContext context,
        PrincipalFailure failure
    )
    {
        context.AddRange(new GapInstance { Id = 7 }, new GapInstance { Id = 8 });
        context.AddRange(
            new JoinedPrincipal
            {
                StorageId = 101,
                GraphId = 7,
                PublicId = s_start,
                Participates = true,
            },
            new JoinedPrincipal
            {
                StorageId = 202,
                GraphId = 7,
                PublicId = s_goal,
                Participates = true,
            });

        if (failure is not PrincipalFailure.Missing)
        {
            context.Add(
                new JoinedPrincipal
                {
                    StorageId = 909,
                    GraphId = failure is PrincipalFailure.WrongScope
                        ? 8
                        : 7,
                    PublicId = s_excluded,
                    Participates = failure is not PrincipalFailure.NonParticipating,
                });
        }
    }

    private static void AddLongParameter(
        DbCommand command,
        string name,
        long value
    )
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.DbType = DbType.Int64;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

    private static async Task SeedProjectionAsync(
        QualificationContext context,
        CancellationToken cancellationToken
    )
    {
        await context.Database.EnsureCreatedAsync(cancellationToken);
        context.AddRange(new GapInstance { Id = 7 }, new GapInstance { Id = 99 }, new GapInstance { Id = 100 });

        for (var value = 1; value <= 7; value++)
        {
            var hostScope = value == 6
                ? 100L
                : 99L;

            context.Add(
                new ProjectedHost
                {
                    StorageId = 100 + value,
                    HostScope = hostScope,
                    PublicId = 900 + value,
                    TenantId = value == 4
                        ? 43
                        : 42,
                    Enabled = value != 3,
                    Allowed = value != 5,
                    SecondGraphMember = false,
                });

            context.Add(
                new Participation
                {
                    StorageId = value,
                    GraphId = 7,
                    Id = value,
                    HostScope = hostScope,
                    HostStorageId = 100 + value,
                });

            if (value is >= 2 and <= 6)
            {
                context.AddRange(
                    new ParticipationEdge
                    {
                        StorageId = value * 2,
                        GraphId = 7,
                        FromId = 1,
                        ToId = value,
                    },
                    new ParticipationEdge
                    {
                        StorageId = value * 2 + 1,
                        GraphId = 7,
                        FromId = value,
                        ToId = 7,
                    });
            }
        }

        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
    }

    private static async Task SeedTenantsAsync(
        QualificationContext context,
        CancellationToken cancellationToken
    )
    {
        await context.Database.EnsureCreatedAsync(cancellationToken);
        context.Add(new GapInstance { Id = 7 });
        context.AddRange(
            new TenantNode
            {
                StorageId = 1,
                GraphId = 7,
                Id = 1,
                TenantId = 1,
                Enabled = true,
            },
            new TenantNode
            {
                StorageId = 2,
                GraphId = 7,
                Id = 2,
                TenantId = 1,
                Enabled = true,
            },
            new TenantNode
            {
                StorageId = 3,
                GraphId = 7,
                Id = 3,
                TenantId = 2,
                Enabled = true,
            },
            new TenantNode
            {
                StorageId = 4,
                GraphId = 7,
                Id = 4,
                TenantId = 2,
                Enabled = true,
            });

        context.AddRange(
            new TenantEdge
            {
                StorageId = 1,
                GraphId = 7,
                FromId = 1,
                ToId = 2,
                TenantId = 1,
                Enabled = false,
            },
            new TenantEdge
            {
                StorageId = 2,
                GraphId = 7,
                FromId = 3,
                ToId = 4,
                TenantId = 2,
                Enabled = true,
            });

        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
    }

    private sealed record PrincipalFacts(
        bool Exists,
        long? GraphId,
        bool? Participates,
        long NativeForeignKeys
    );

    private sealed record RentalObservation(
        QualificationContext Context,
        DbContextId Rental,
        IModel Model,
        bool Visible,
        bool Hidden,
        bool Answer,
        string ExistenceSql,
        NativeCommandObservation[] Commands,
        int OpenReaders,
        bool SameTransaction
    );

    /// <summary>Uses public Guid identities over existing long physical relationships.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class JoinedGraph : GraphAccess<long, Guid>;

    /// <summary>Uses participation identities independently of their projected host scopes.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ParticipationGraph : GraphAccess<long, long>;

    /// <summary>Selects a deliberately different graph population over projected hosts.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ProjectedHostGraph : GraphAccess<long, long>;

    /// <summary>Uses host-filtered rows inside a genuinely pooled context.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TenantGraph : GraphAccess<long, long>;

    /// <summary>An existing host graph instance shared by the independent test definitions.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class GapInstance : INativeHostEntity
    {
        /// <summary>Gets or sets the complete graph identity.</summary>
        public long Id { get; set; }
    }

    /// <summary>A real long principal with a distinct public Guid and source-participation flag.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class JoinedPrincipal : INativeHostEntity
    {
        /// <summary>Gets or sets the physical principal identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the complete graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the canonical public node identity.</summary>
        public Guid PublicId { get; set; }

        /// <summary>Gets or sets this graph's population participation.</summary>
        public bool Participates { get; set; }
    }

    /// <summary>A physical host relationship whose endpoints retain their existing long FKs.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class JoinedOriginal : INativeHostEntity
    {
        /// <summary>Gets or sets the physical edge identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the complete graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the physical source FK.</summary>
        public long FromStorageId { get; set; }

        /// <summary>Gets or sets the physical target FK.</summary>
        public long ToStorageId { get; set; }

        /// <summary>Gets or sets the actual mapped source navigation.</summary>
        public JoinedPrincipal Source { get; set; } = null!;

        /// <summary>Gets or sets the actual mapped target navigation.</summary>
        public JoinedPrincipal Target { get; set; } = null!;
    }
}
