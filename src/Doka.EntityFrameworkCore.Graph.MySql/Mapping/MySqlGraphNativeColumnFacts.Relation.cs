namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphNativeColumnFacts
{
    /// <summary>Permits native read comparison through one canonical schema use and fresh held domains.</summary>
    /// <remarks>It grants neither write assignability, FK enforcement, row existence nor participation.</remarks>
    internal sealed class Relation : IDisposable
    {
        private readonly ProtectedColumns? _copiedColumns;
        private readonly ProtectedColumns _destinationColumns;
        private readonly MySqlGraphMutationScope _frame;
        private readonly ProtectedColumns _originColumns;
        private readonly bool _originNullable;
        private bool _disposed;

        private Relation(
            MySqlGraphMutationScope frame,
            IProperty origin,
            IProperty destination,
            bool originNullable,
            bool destinationNullable,
            ProtectedColumns originColumns,
            ProtectedColumns destinationColumns,
            ProtectedColumns? copiedColumns
        )
        {
            _frame = frame;
            Origin = origin;
            Destination = destination;
            _originNullable = originNullable;
            DestinationNullable = destinationNullable;
            _originColumns = originColumns;
            _destinationColumns = destinationColumns;
            _copiedColumns = copiedColumns;
        }

        internal IProperty Origin { get; }
        internal IProperty Destination { get; }
        internal bool DestinationNullable { get; }

        /// <summary>Revokes only this comparison token; the original held-domain owners remain borrowed.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _frame.Execution.Release(1);
        }

        /// <summary>Requires an exact copied address use selected from the actual shared schema.</summary>
        internal static Relation ForPrivateUse(
            MySqlGraphMutationScope frame,
            GraphBinding definition,
            GraphPrivateProofSchema.Binding binding,
            int coordinateIndex,
            int useIndex,
            ProtectedColumns sourceColumns,
            ProtectedColumns privateColumns
        )
        {
            RequireDefinition(frame, definition, CancellationToken.None);
            var canonical = Canonical(definition, binding);
            var projection = Project(canonical, coordinateIndex, useIndex, false);
            var origin = projection.Property
                ?? throw Unsupported("A literal private coordinate cannot borrow an observed column operand.");

            var destination = canonical.Origins[coordinateIndex].Stored;
            var first = sourceColumns.RequireSource(frame, definition, origin);
            var second = privateColumns.RequirePrivate(frame, definition, canonical, destination);

            if (!SameCopiedDomain(first, second))
            {
                throw Unsupported("The private coordinate differs from its actual copied native equality domain.");
            }

            return Create(
                frame,
                origin,
                destination,
                first.Nullable,
                second.Nullable,
                sourceColumns,
                privateColumns,
                null);
        }

        /// <summary>Checks an opposite endpoint's source, copied field and private field independently.</summary>
        internal static Relation ForReversedPrivateUse(
            MySqlGraphMutationScope frame,
            GraphBinding definition,
            GraphPrivateProofSchema.Binding binding,
            int coordinateIndex,
            int useIndex,
            ProtectedColumns sourceColumns,
            ProtectedColumns copiedColumns,
            ProtectedColumns privateColumns
        )
        {
            RequireDefinition(frame, definition, CancellationToken.None);
            var canonical = Canonical(definition, binding);
            var projection = Project(canonical, coordinateIndex, useIndex, true);
            var origin = projection.Property
                ?? throw Unsupported("A literal reversed coordinate has no observed native column operand.");

            var copied = projection.CopiedProperty
                ?? throw Unsupported("A reversed mapped coordinate lost its original copied native field.");

            var destination = canonical.Origins[coordinateIndex].Stored;
            var first = sourceColumns.RequireSource(frame, definition, origin);
            var middle = copiedColumns.RequireSource(frame, definition, copied);
            var second = privateColumns.RequirePrivate(frame, definition, canonical, destination);

            if (!SameCopiedDomain(middle, second))
            {
                throw Unsupported("The private coordinate differs from its original copied native field.");
            }

            if (projection.Origin is GraphPrivateProofSchema.ForeignKeyOrigin foreign)
            {
                RequireForeignKey(canonical, foreign);

                if (!ReferenceEquals(origin, foreign.Principal)
                    || !ReferenceEquals(copied, foreign.Dependent)
                    || !SameForeignKeyDomain(first, middle))
                {
                    throw Unsupported("The declared FK fields have incompatible actual native equality domains.");
                }
            }
            else if (projection.Origin is GraphPrivateProofSchema.EndpointOrigin
                ? !SameEndpointComparisonDomain(first, middle)
                : !SameCopiedDomain(first, middle))
            {
                throw Unsupported("The opposite endpoint requires qualified native comparison-domain compatibility.");
            }

            return Create(
                frame,
                origin,
                destination,
                first.Nullable,
                second.Nullable,
                sourceColumns,
                privateColumns,
                copiedColumns);
        }

        /// <summary>Derives only the inverse native equality permission from these same current witnesses.</summary>
        internal Relation Reverse()
        {
            RequireCurrent(_frame, Origin, Destination);

            return Create(
                _frame,
                Destination,
                Origin,
                DestinationNullable,
                _originNullable,
                _destinationColumns,
                _originColumns,
                _copiedColumns);
        }

        /// <summary>Requires this exact origin/destination pair and all original native domain lifetimes.</summary>
        internal void RequireCurrent(
            MySqlGraphMutationScope frame,

            // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
            IProperty origin,

            // WHY: The destination is only checked against this relation's own destination property.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
            IProperty destination
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!ReferenceEquals(frame, _frame)
                || !ReferenceEquals(origin, Origin)
                || !ReferenceEquals(destination, Destination))
            {
                throw Invariant("The native comparison relation belongs to another frame or property pair.");
            }

            _originColumns.RequireCurrent(frame);
            _destinationColumns.RequireCurrent(frame);
            _copiedColumns?.RequireCurrent(frame);
        }

        private static Relation Create(
            MySqlGraphMutationScope frame,
            IProperty origin,
            IProperty destination,
            bool originNullable,
            bool destinationNullable,
            ProtectedColumns originColumns,
            ProtectedColumns destinationColumns,
            ProtectedColumns? copiedColumns
        )
        {
            frame.Execution.Retain(1);

            try
            {
                return new Relation(
                    frame,
                    origin,
                    destination,
                    originNullable,
                    destinationNullable,
                    originColumns,
                    destinationColumns,
                    copiedColumns);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(
                    MySqlGraphMutationCleanup.Release(
                        frame.Boundary,
                        frame.Execution,
                        1,
                        primary));

                throw;
            }
        }

        private static GraphPrivateProofSchema.AddressProjection Project(
            GraphPrivateProofSchema.Binding canonical,
            int coordinateIndex,
            int useIndex,
            bool reversed
        )
        {
            if ((uint)coordinateIndex >= (uint)canonical.Origins.Count
                || (uint)useIndex >= (uint)canonical.Origins[coordinateIndex].Uses.Count)
            {
                throw Unsupported("A native relation requires one actual canonical address use.");
            }

            return GraphPrivateProofSchema.Project(canonical, coordinateIndex, useIndex, reversed);
        }

        private static void RequireForeignKey(
            GraphPrivateProofSchema.Binding binding,
            GraphPrivateProofSchema.ForeignKeyOrigin foreign
        )
        {
            var owner = binding.Owner ?? throw Unsupported("A private FK use has no actual declared owner.");
            var key = foreign.Key;
            var dependent = key
                .DependentForeignKey
                .Select(property => property.Metadata)
                .ToArray();

            var principal = key
                .PrincipalKey
                .Select(property => property.Metadata)
                .ToArray();

            var position = Array.IndexOf(dependent, foreign.Dependent);

            if (position < 0
                || principal.Length != dependent.Length
                || !ReferenceEquals(principal[position], foreign.Principal)
                || owner
                    .Metadata
                    .GetForeignKeys()
                    .All(candidate => !(candidate.Properties.SequenceEqual(dependent)
                        && candidate.PrincipalKey.Properties.SequenceEqual(principal)
                        && candidate.PrincipalEntityType.Name == key.PrincipalEntityName
                        && (key.NavigationName is null || candidate.DependentToPrincipal?.Name == key.NavigationName))))
            {
                throw Unsupported("The private use is not this owner's actual declared complete FK correspondence.");
            }
        }
    }
}
