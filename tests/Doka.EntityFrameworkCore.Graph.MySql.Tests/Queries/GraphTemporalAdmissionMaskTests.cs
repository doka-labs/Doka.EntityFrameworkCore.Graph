namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Verifies the single-source native transport of independent temporal endpoint flags.</summary>
public sealed partial class GraphTemporalAdmissionMaskTests
{
    private static readonly int[] s_expectedInt00000 =
    [
        0,
        0,
        0,
        0,
        0,
    ];

    private static readonly int[] s_expectedInt33120 =
    [
        3,
        3,
        1,
        2,
        0,
    ];

    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Initializes the service with the borrowed Host context.</summary>
    /// <param name="fixture">The isolated native database fixture shared by the selected targets.</param>
    public GraphTemporalAdmissionMaskTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets each selected native target with empty and duplicate-bearing admission relations.</summary>
    public static TheoryData<string, bool> Targets
    {
        get
        {
            var data = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                data.Add(targets[index].Alias, false);
                data.Add(targets[index].Alias, true);
            }

            return data;
        }
    }

    /// <summary>Gets independent unrestricted admission controls for each selected native target.</summary>
    public static TheoryData<string, bool> AliasCases => Targets;

    /// <summary>Exercises the actual provider-family predicates without materializing admission keys.</summary>
    private static IQueryable<int> Query(
        NativeContext context
    )
    {
        var root = context
            .Set<NativeNode>()
            .FromSqlRaw("SELECT Id FROM `graph_pair_admission`")
            .AsNoTracking();

        var admitted = Expression.Parameter(typeof(NativeNode), "admitted");
        var edge = Expression.Parameter(typeof(NativeEdge), "edge");
        var key = Expression.Property(admitted, nameof(NativeNode.Id));
        var sourceMatches = Expression.Equal(key, Expression.Property(edge, nameof(NativeEdge.FromId)));
        var targetMatches = Expression.Equal(key, Expression.Property(edge, nameof(NativeEdge.ToId)));
        Expression mask;

        if (context.Database.IsMariaDb())
        {
            // WHY: Production installs PairMask only for MySQL; MariaDB retains independent native predicates.
            var sourceAllowed = MySqlGraphSourceQuery.Any(root, Expression.Lambda(sourceMatches, admitted));
            var targetAllowed = MySqlGraphSourceQuery.Any(root, Expression.Lambda(targetMatches, admitted));
            mask = Expression.Add(
                Expression.Condition(sourceAllowed, Expression.Constant(1), Expression.Constant(0)),
                Expression.Condition(targetAllowed, Expression.Constant(2), Expression.Constant(0)));
        }
        else
        {
            mask = MySqlGraphTemporalAdmissionQuery.PairMask(root, admitted, sourceMatches, targetMatches);
        }

        return context
            .Set<NativeEdge>()
            .OrderBy(row => row.FromId)
            .ThenBy(row => row.ToId)
            .Select(Expression.Lambda<Func<NativeEdge, int>>(mask, edge));
    }

    /// <summary>Shares one physical node population through restricted and unrestricted participation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AliasGraph : GraphAccess<long, long, long>;

    /// <summary>Supplies the independently selected ordinary admission projection.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AliasData : INativeHostEntity
    {
        /// <summary>Records accidental Host construction during native reads.</summary>
        public AliasData()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical projection identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets ordinary traversal permission.</summary>
        public bool Allowed { get; set; }
    }

    /// <summary>Retains the exact same original row under both participation aliases.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AliasNode : INativeHostEntity
    {
        /// <summary>Records accidental Host construction during native reads.</summary>
        public AliasNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical and canonical identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the restricted alias's projection reference.</summary>
        public long RestrictedDataId { get; set; }

        /// <summary>Gets or sets the unrestricted alias's projection reference.</summary>
        public long UnrestrictedDataId { get; set; }

        /// <summary>Gets or sets the restricted alias's ordinary admission data.</summary>
        public AliasData RestrictedData { get; set; } = null!;

        /// <summary>Gets or sets the unrestricted alias's ordinary admission data.</summary>
        public AliasData UnrestrictedData { get; set; } = null!;

        /// <summary>Gets or sets restricted temporal presence, deliberately false in this fixture.</summary>
        public bool Present { get; set; }

        /// <summary>Gets or sets the optional restricted lower bound.</summary>
        public DateTime? Start { get; set; }

        /// <summary>Gets or sets the optional restricted upper bound.</summary>
        public DateTime? End { get; set; }
    }

    /// <summary>Connects the two actual originals without an independent temporal edge condition.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AliasEdge : INativeHostEntity
    {
        /// <summary>Records accidental Host construction during native reads.</summary>
        public AliasEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the independent edge identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the source canonical coordinate.</summary>
        public long Source { get; set; }

        /// <summary>Gets or sets the target canonical coordinate.</summary>
        public long Target { get; set; }
    }
}
