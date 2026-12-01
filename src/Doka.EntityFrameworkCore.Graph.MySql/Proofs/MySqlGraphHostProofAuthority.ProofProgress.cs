namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphHostProofAuthority
{
    /// <summary>Retains verified-progress values; it owns no context, update entry or execution lifetime.</summary>
    internal sealed class ProofProgress
    {
        private readonly List<Coverage> _coverage = [];

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private object? _currentIncarnation;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private object? _currentVersion;

        internal ProofProgress(
            MySqlGraphHostProofStore.CurrentComponent version,
            MySqlGraphHostProofStore.CurrentComponent incarnation,
            bool hasBaseline = true
        )
        {
            VersionOwner = version.Owner;
            IncarnationOwner = incarnation.Owner;
            VersionProperty = version.Property;
            IncarnationProperty = incarnation.Property;
            _currentVersion = version.Value;
            _currentIncarnation = incarnation.Value;
            HasBaseline = hasBaseline;
        }

        internal MySqlGraphHostProofStore.OwnerAddress VersionOwner { get; }
        internal MySqlGraphHostProofStore.OwnerAddress IncarnationOwner { get; }
        internal IProperty VersionProperty { get; }
        internal IProperty IncarnationProperty { get; }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal object? CurrentVersion => Snapshot(VersionProperty, _currentVersion);

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal object? CurrentIncarnation => Snapshot(IncarnationProperty, _currentIncarnation);
        internal bool Published { get; private set; }
        internal bool HasBaseline { get; }
        internal bool Retired { get; private set; }

        internal long RetainedCount => 3L
            + VersionOwner.Properties.Count
            + IncarnationOwner.Properties.Count
            + _coverage.Count;

        // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
        // object.
        private static object? Snapshot(
            IProperty property,
            object? value
        ) => GraphHostProofValueSnapshots.Snapshot(property, value);

        internal bool HasCoverage(
            GraphModelDescriptor definition,
            GraphHostReadProofDescriptor proof
        )
        {
            var shape = definition.StorageShape
                ?? throw Invalid("A declared Host proof has no complete immutable storage shape.");

            return _coverage.Any(item => item.Definition == definition.Identity
                && item.Proof == proof.Name
                && item.Format == shape.Format
                && item.Document == shape.Document);
        }

        internal void AddCoverage(
            GraphModelDescriptor definition,
            GraphHostReadProofDescriptor proof
        )
        {
            var shape = definition.StorageShape!;
            _coverage.Add(new Coverage(definition.Identity, proof.Name, shape.Format, shape.Document));
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal void Advance(
            object? version,
            object? incarnation,
            bool nativeSuccessorChanged
        )
        {
            _currentVersion = version;
            _currentIncarnation = incarnation;

            // WHY: Same-value SQL does not make the ordinary baseline own-write-visible.
            // Actual native token advancement does, including an advancing database trigger.
            Published |= nativeSuccessorChanged;
        }

        internal void Retire()
        {
            Retired = true;
            Published = true;
        }

        internal void Restore(
            BeforeImage image
        )
        {
            _currentVersion = image.Version;
            _currentIncarnation = image.Incarnation;
            Published = image.Published;
            Retired = image.Retired;
            _coverage.RemoveRange(image.CoverageCount, _coverage.Count - image.CoverageCount);
        }

        private sealed record Coverage(
            string Definition,
            string Proof,
            int Format,
            string Document
        );

        /// <summary>Journals one finite prefix while the real native frame owns its metadata mutation.</summary>
        internal sealed class BeforeImage
        {
            public BeforeImage(
                ProofProgress progress,
                bool added
            )
            {
                Progress = progress;
                Added = added;
                Version = progress.CurrentVersion;
                Incarnation = progress.CurrentIncarnation;
                Published = progress.Published;
                Retired = progress.Retired;
                CoverageCount = progress._coverage.Count;
            }

            internal ProofProgress Progress { get; }

            internal bool Added { get; }

            // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
            // ADO.NET exchange them as object.
            internal object? Version { get; }

            // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
            // ADO.NET exchange them as object.
            internal object? Incarnation { get; }
            internal bool Published { get; }
            internal bool Retired { get; }
            internal int CoverageCount { get; }
        }
    }
}
