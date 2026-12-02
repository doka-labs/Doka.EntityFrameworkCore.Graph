namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphWriterSourceQuery
{
    internal sealed partial class BoundRoot
    {
        /// <summary>Creates a validated borrower of the existing logical frame and physical source.</summary>
        internal static BoundRoot Create(
            MySqlGraphMutationScope frame,
            GraphSourceDescriptor source,
            GraphInstanceKey graphKey,
            IReadOnlyList<IProperty> address,
            IReadOnlyList<object?> values,
            MySqlGraphWriterLock locking,
            IReadOnlyList<IProperty>? selected = null
        ) => new(
            frame,
            source,
            graphKey,
            address,
            values,
            locking,
            selected);

        /// <summary>Retains only the actual operation owner selected before its source acquisition.</summary>
        internal static BoundRoot CreateOwned(
            MySqlGraphWriteProtection owner,
            GraphSourceDescriptor source,
            IReadOnlyList<IProperty> address,
            IReadOnlyList<object?> values,
            MySqlGraphWriterLock locking,
            IReadOnlyList<IProperty>? selected = null,
            MySqlGraphNativeProtectionRead.Prefix? nativeAddress = null
        )
        {
            owner.ValidateSourceOperand(owner.Frame);

            return new BoundRoot(
                owner.Frame,
                source,
                owner.GraphKey,
                address,
                values,
                locking,
                selected,
                owner: owner,
                nativeAddress: nativeAddress);
        }

        /// <summary>Derives a range only from the actual qualified Host purpose and its native operand.</summary>
        internal static BoundRoot CreateHostRange(
            MySqlGraphWriteProtection.HostRangeRead purpose
        )
        {
            var owner = purpose.Owner;
            purpose.ValidateCurrent(owner.Frame, purpose.Source);

            return new BoundRoot(
                owner.Frame,
                purpose.Source,
                owner.GraphKey,
                purpose.Properties,
                purpose.Values,
                MySqlGraphWriterLock.Share,
                sourceRead: purpose.Read,
                owner: owner,
                nativeAddress: purpose.NativeAddress,
                hostRange: purpose);
        }

        internal static BoundRoot CreateCanonicalPrincipal(
            MySqlGraphWriteProtection.CanonicalPrincipalRead purpose,
            IReadOnlyList<IProperty> selected,
            LambdaExpression? participation,
            MySqlGraphNativeReadDependency dependency,
            MySqlGraphNativeReadDependency.RowInputs? inputs = null,
            IReadOnlyList<(int Input, IProperty Property)>? uses = null
        )
        {
            purpose.ValidateOwner(purpose.Owner);

            return new BoundRoot(
                purpose.Frame,
                purpose.Source,
                purpose.GraphOperand,
                [],
                [],
                MySqlGraphWriterLock.Share,
                selected,
                owner: purpose.Owner,
                participation: participation,
                dependency: dependency,
                canonical: purpose,
                inputs: inputs,
                uses: uses);
        }

        /// <summary>
        /// Derives frame, source and the one borrowed operand only from the actual source capability.
        /// </summary>
        internal static BoundRoot Create(
            MySqlGraphNativeProofGuard.SourceRead read,
            IReadOnlyList<IProperty> address,
            IReadOnlyList<object?> values,
            MySqlGraphWriterLock locking,
            IReadOnlyList<IProperty>? selected = null,
            MySqlGraphNativeProtectionRead.Prefix? nativeAddress = null
        )
        {
            ArgumentNullException.ThrowIfNull(read);
            read.ValidateCurrent(read.Frame, read.Source);

            return new BoundRoot(
                read.Frame,
                read.Source,
                read.GraphOperand,
                address,
                values,
                locking,
                selected,
                read,
                nativeAddress: nativeAddress);
        }

        /// <summary>Derives feature scope and native closure only from the original maintenance owner.</summary>
        internal static BoundRoot CreateFeature(
            MySqlGraphWriteProtection owner,
            GraphSourceDescriptor source,
            IReadOnlyList<IProperty> selected,
            LambdaExpression? participation,
            MySqlGraphFeatureProtection.Protection physical,
            MySqlGraphNativeProofGuard.SourceRead? read,
            MySqlGraphNativeReadDependency dependency = default,
            MySqlGraphNativeReadDependency.RowInputs? inputs = null,
            IReadOnlyList<(int Input, IProperty Property)>? uses = null,
            MySqlGraphNativeProtectionRead.Prefix? nativeAddress = null
        ) => new(
            owner.Frame,
            source,
            owner.GraphKey,
            [],
            [],
            MySqlGraphWriterLock.Share,
            selected,
            read,
            physical,
            owner: owner,
            participation: participation,
            dependency: dependency,
            inputs: inputs,
            uses: uses,
            nativeAddress: nativeAddress);

        /// <summary>Reuses actual complete structural maintenance barriers and selected source admission.</summary>
        internal static BoundRoot CreateMaintenance(
            MySqlGraphWriteProtection.MaintenanceScope scope,
            GraphSourceDescriptor source,
            IReadOnlyList<IProperty> selected,
            LambdaExpression? participation,
            MySqlGraphNativeProofGuard.SourceRead? read,
            MySqlGraphNativeReadDependency dependency = default,
            MySqlGraphNativeReadDependency.RowInputs? inputs = null,
            IReadOnlyList<(int Input, IProperty Property)>? uses = null
        )
        {
            var owner = scope.Protection;

            if (GraphSourceScope.IsAuxiliary(source.Kind))
            {
                throw Unsupported("An auxiliary source requires its complete physical owner closure.");
            }

            read?.ValidateOwner(owner);

            return new BoundRoot(
                owner.Frame,
                source,
                owner.GraphKey,
                [],
                [],
                MySqlGraphWriterLock.Share,
                selected,
                read,
                owner: owner,
                participation: participation,
                dependency: dependency,
                inputs: inputs,
                uses: uses);
        }

        /// <summary>
        /// Validates the original live frame/source and borrowed operation operand before dependent use.
        /// </summary>
        /// <remarks>This checks internal provenance, not public key equality or arbitrary array authenticity.</remarks>
        internal void ValidateOwner(

            // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
            MySqlGraphMutationScope frame,

            // WHY: The source is only checked against the writer root's own source.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
            GraphSourceDescriptor source,

            // WHY: The graph operand is only checked against the writer root's borrowed scope operand.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
            GraphInstanceKey graphOperand,
            MySqlGraphWriteProtection? owner = null
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!ReferenceEquals(_frame, frame)
                || !ReferenceEquals(_source, source)
                || !ReferenceEquals(_graphKey, graphOperand))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.InvalidRequest,
                    "The writer root does not belong to this actual frame, source and borrowed scope operand.");
            }

            if (_sourceRead is not null)
            {
                _sourceRead.ValidateOwner(
                    owner
                    ?? throw new GraphQueryException(
                        GraphQueryFailureReason.InvalidRequest,
                        "A protected source root requires its actual operation owner."));
            }

            if (_canonical is { } canonical)
            {
                canonical.ValidateOwner(
                    owner
                    ?? throw Invariant("The canonical principal root requires its original operation owner."));
            }

            _frame.Validate(_frame.Execution.CancellationToken);
        }

        /// <summary>Requires the exact canonical purpose used by this private native-root constructor.</summary>
        internal void RequireCanonicalPurpose(
            MySqlGraphWriteProtection.CanonicalPrincipalRead purpose
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!ReferenceEquals(_canonical, purpose))
            {
                throw Invariant("The native root was not constructed for this actual canonical principal purpose.");
            }

            purpose.ValidateOwner(_owner ?? throw Invariant("The canonical root has no actual native owner."));
        }
    }
}
