namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Describes the exact native producer and dependency envelope consumed by callback qualification.</summary>
internal sealed partial class MySqlGraphCommandExecutionObservation
{
    /// <summary>Holds the single closed command envelope and its existing borrowed dependencies.</summary>
    /// <remarks>Parameter snapshots transfer exclusively from their builder to this producer.</remarks>
    internal readonly struct Envelope
    {
        private Envelope(
            Purpose purpose,
            bool cleanup,
            string? sql,
            MySqlGraphNativeParameter[]? parameters,
            int? timeout = null,
            MySqlGraphNativeReadDependency? dependency = null,
            MySqlGraphDirectQuery? sourceOwner = null,
            MySqlGraphDirectQuery.PointRelation? pointOwner = null
        )
        {
            Purpose = purpose;
            Cleanup = cleanup;
            ExpectedSql = sql;
            Parameters = parameters;
            Timeout = timeout;
            Dependency = dependency;
            SourceOwner = sourceOwner;
            PointOwner = pointOwner;
        }

        internal Purpose Purpose { get; }
        internal bool Cleanup { get; }
        internal string? ExpectedSql { get; }
        internal MySqlGraphNativeParameter[]? Parameters { get; }
        internal int? Timeout { get; }
        internal MySqlGraphNativeReadDependency? Dependency { get; }
        internal MySqlGraphDirectQuery? SourceOwner { get; }
        internal MySqlGraphDirectQuery.PointRelation? PointOwner { get; }

        internal static Envelope Command(
            bool cleanup
        ) => new(Purpose.Command, cleanup, null, null);

        internal static Envelope Protection(
            bool cleanup,
            string sql,
            MySqlGraphNativeParameter[]? parameters
        ) => new(Purpose.ProtectionRead, cleanup, sql, parameters);

        internal static Envelope Metadata(
            bool cleanup,
            string sql,
            MySqlGraphNativeParameter[] parameters
        ) => new(Purpose.MetadataRead, cleanup, sql, parameters);

        internal static Envelope Workspace(
            bool cleanup,
            string sql,
            MySqlGraphNativeParameter[] parameters,
            MySqlGraphNativeReadDependency inputs
        ) => new(Purpose.Workspace, cleanup, sql, parameters, dependency: inputs);

        internal static Envelope Ordinary(
            string sql,
            int timeout,
            MySqlGraphNativeParameter[] parameters,
            MySqlGraphDirectQuery? source,
            MySqlGraphDirectQuery.PointRelation? point
        ) => new(
            Purpose.OrdinaryRead,
            false,
            sql,
            parameters,
            timeout,
            sourceOwner: source,
            pointOwner: point);

        internal static Envelope Typed(
            MySqlGraphNativeReadDependency dependency
        ) => new(Purpose.TypedRead, false, null, null, dependency: dependency);

        internal Envelope SealTyped(
            string sql,
            int timeout,
            MySqlGraphNativeParameter[] parameters
        ) => Purpose is Purpose.TypedRead
            ? new Envelope(Purpose.TypedRead, Cleanup, sql, parameters, timeout, Dependency)
            : throw TypedFailure("Only a typed producer can seal its actual initialized EF command.");
    }
}
