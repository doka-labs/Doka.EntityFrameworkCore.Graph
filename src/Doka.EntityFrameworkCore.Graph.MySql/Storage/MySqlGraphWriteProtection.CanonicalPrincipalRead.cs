namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWriteProtection
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    /// <summary>Owns the exact declared Host-principal purpose under already acquired native source barriers.</summary>
    internal sealed class CanonicalPrincipalRead
    {
        private readonly long _effectVersion;
        private readonly MySqlGraphNativeLocator _locator;
        private readonly MySqlGraphNativeProtectionRead.Prefix _scope;
        private readonly MySqlGraphMutationTable _table;

        private CanonicalPrincipalRead(
            MySqlGraphWriteProtection owner,
            GraphSourceDescriptor dependent,
            GraphKeyDescriptor endpoint,
            GraphSourceDescriptor principal,
            MySqlGraphMutationTable table,
            MySqlGraphNativeLocator locator,
            MySqlGraphNativeProtectionRead.Prefix scope,
            MySqlGraphNativeProofGuard.CanonicalPrincipalProof? proof
        )
        {
            Owner = owner;
            Dependent = dependent;
            Endpoint = endpoint;
            Source = principal;
            Proof = proof;
            _table = table;
            _locator = locator;
            _scope = scope;
            _effectVersion = owner._maintenanceEffectVersion;
        }

        internal MySqlGraphWriteProtection Owner { get; }
        internal MySqlGraphMutationScope Frame => Owner.Frame;
        internal GraphBinding Binding => Owner.Binding;
        internal GraphSourceDescriptor Dependent { get; }
        internal GraphKeyDescriptor Endpoint { get; }
        internal GraphSourceDescriptor Source { get; }
        internal GraphInstanceKey GraphOperand => Owner.GraphKey;
        internal MySqlGraphNativeProofGuard.CanonicalPrincipalProof? Proof { get; }

        internal static async ValueTask<CanonicalPrincipalRead> BindAsync(
            MySqlGraphWriteProtection owner,
            GraphSourceDescriptor dependent,
            GraphKeyDescriptor endpoint,
            CancellationToken cancellationToken
        )
        {
            owner.ValidateSourceOperand(owner.Frame);
            owner.RequireDeclaredSource(dependent);
            var principal = owner.Descriptor.Sources.SingleOrDefault(source =>
                    source.Path == endpoint.PrincipalSourcePath)
                ?? throw Invariant("The declared canonical endpoint has no actual principal source.");

            var navigation = endpoint.NavigationName is { } name
                ? dependent.Metadata.FindNavigation(name)
                : null;

            if (!(ReferenceEquals(dependent.SourceKey, endpoint)
                    || ReferenceEquals(dependent.TargetKey, endpoint)
                    || dependent.Roles.Any(role => ReferenceEquals(role.KeyBinding, endpoint)))
                || principal.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode)
                || endpoint.PrincipalEntityName != principal.Metadata.Name
                || navigation is null
                || navigation.TargetEntityType.Name != principal.Metadata.Name
                || endpoint.DependentForeignKey.Count == 0
                || !navigation.ForeignKey.Properties.SequenceEqual(
                    endpoint.DependentForeignKey.Select(property => property.Metadata))
                || !navigation.ForeignKey.PrincipalKey.Properties.SequenceEqual(
                    endpoint.PrincipalKey.Select(property => property.Metadata))
                || principal.Key is not { } canonical
                || canonical.CanonicalType != endpoint.CanonicalType
                || !canonical
                    .Properties
                    .Select(property => property.Metadata)
                    .SequenceEqual(
                        endpoint.CanonicalPrincipalKey.Select(property => property.Metadata)))
            {
                throw Invariant("A canonical read requires the exact declared endpoint and complete Host FK.");
            }

            var support = MySqlGraphWriterSourceQuery.InspectCanonicalShape(owner.Binding, principal);
            await owner
                .EnsureSourceLocatorAsync(principal, cancellationToken)
                .ConfigureAwait(false);

            await owner
                .EnsureSourceReadBasisAsync(principal, cancellationToken)
                .ConfigureAwait(false);

            var locator = owner.RequireSourceLocator(principal);
            var scope = owner.TryRequireSourceScope(principal)
                ?? throw Invariant("A canonical principal requires its actual complete native graph scope.");

            MySqlGraphNativeProofGuard.CanonicalPrincipalProof? proof = null;

            if (owner.SourceWitnesses.TryRequireGuardedRead(principal) is not null)
            {
                proof = await (owner._sourceGuard ?? throw Invariant("The selected principal guard is absent."))
                    .OpenCanonicalPrincipalProofAsync(owner, dependent, endpoint, principal, cancellationToken)
                    .ConfigureAwait(false);
            }
            else if (owner._sourceGuard is not null
                && owner.Descriptor.HostReadProofs.Any(declaration =>
                    declaration.SourcePaths.Contains(principal.Path, StringComparer.Ordinal)
                    || ReferenceEquals(declaration.OwnerSource, principal)))
            {
                throw Invariant("The declared principal proof was not selected before native acquisition.");
            }

            if (support.Status is GraphSupportStatus.Conditional
                && proof is null)
            {
                throw Unsupported("The canonical Host filter requires its actual selected protection union.");
            }

            var table = owner.SourceWitnesses.ModelTable(principal.Metadata);
            var read = new CanonicalPrincipalRead(
                owner,
                dependent,
                endpoint,
                principal,
                table,
                locator,
                scope,
                proof);

            read.ValidateCurrent(owner.Frame, principal);

            return read;
        }

        /// <summary>Reobserves the captured original B/header/P union without acquiring another baseline.</summary>
        internal Task ObserveCapturedAsync(
            CancellationToken cancellationToken
        )
        {
            ValidateOwner(Owner);

            return Owner.ObserveCanonicalPageAsync(this, null, cancellationToken);
        }

        /// <summary>Checks exact original purpose, native scope, presence facts and current effect version.</summary>
        internal void ValidateCurrent(
            MySqlGraphMutationScope frame,
            GraphSourceDescriptor source
        )
        {
            Owner.ValidateSourceOperand(frame);

            if (!ReferenceEquals(Source, source)
                || _effectVersion != Owner._maintenanceEffectVersion)
            {
                throw Invariant("The canonical principal purpose belongs to another source or effect version.");
            }

            _locator.RequireCurrent(frame, _table);
            _scope.RequireCurrent(frame, _table);
            Owner.RequireSourceReadBasis(Source);
            Proof?.ValidateOwner(Owner);
        }

        internal void ValidateOwner(
            MySqlGraphWriteProtection owner
        )
        {
            if (!ReferenceEquals(Owner, owner))
            {
                throw Invariant("The canonical principal purpose belongs to another native operation owner.");
            }

            ValidateCurrent(owner.Frame, Source);
        }
    }
}
