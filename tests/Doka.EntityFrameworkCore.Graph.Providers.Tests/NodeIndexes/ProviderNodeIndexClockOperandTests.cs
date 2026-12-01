namespace Doka.Graph.Providers.Tests;

/// <summary>Compares process and database boundaries through actual PostgreSQL timestamp(6) transport.</summary>
public sealed partial class ProviderNodeIndexClockOperandTests
{
    private readonly ProviderDatabaseFixture _fixture;

    /// <summary>Reuses the existing provider fixture and its isolated native database owner.</summary>
    public ProviderNodeIndexClockOperandTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Qualifies both epoch sides on each expressly selected PostgreSQL engine.</summary>
    public static TheoryData<string, bool> Cases
    {
        get
        {
            var result = new TheoryData<string, bool>();
            var targets = ProviderTarget.Selected();

            // WHY: A non-PostgreSQL selection must not accidentally start another provider's container.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                if (targets[index].IsPostgres)
                {
                    result.Add(targets[index].Alias, false);
                    result.Add(targets[index].Alias, true);
                }
            }

            return result;
        }
    }

    /// <summary>Binds complete native graph and node keys.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ClockGraph : GraphAccess<int, long>;

    /// <summary>Provides one actual graph instance.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Instance
    {
        /// <summary>Gets or sets its complete graph key.</summary>
        public int Id { get; set; }
    }

    /// <summary>Provides finite stored instants independent of caller boundary precision.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Node
    {
        /// <summary>Gets or sets the graph key.</summary>
        public int GraphId { get; set; }

        /// <summary>Gets or sets the node key.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the exact stored clock value.</summary>
        public DateTime Clock { get; set; }

        /// <summary>Gets or sets the explicitly UTC stored offset clock.</summary>
        public DateTimeOffset OffsetClock { get; set; }

        /// <summary>Gets or sets the native time-of-day value.</summary>
        public TimeOnly Time { get; set; }

        /// <summary>Gets or sets the signed native interval value.</summary>
        public TimeSpan Duration { get; set; }
    }
}
