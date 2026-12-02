namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphObservedRelation
{
    /// <summary>Borrows an actual base read and finite published populations through query cleanup.</summary>
    internal sealed class ObservedQueryInputs : IDisposable
    {
        private readonly MySqlGraphNativeReadDependency _base;
        private readonly GraphBinding _binding;
        private readonly MySqlGraphDirectQuery.PointRelation? _ownerPoints;
        private readonly MySqlGraphNativeReadDependency.RowInputs? _privateInputs;
        private readonly MySqlGraphObservedRelation? _relationOnly;
        private readonly MySqlGraphObservedRelation[] _relations;
        private bool _disposed;

        private ObservedQueryInputs(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphNativeReadDependency dependency,
            MySqlGraphObservedRelation[] relations,
            MySqlGraphObservedRelation? relationOnly = null,
            MySqlGraphNativeReadDependency.RowInputs? privateInputs = null,
            MySqlGraphDirectQuery.PointRelation? ownerPoints = null
        )
        {
            Frame = frame;
            _binding = binding;
            _base = dependency;
            _relations = relations;
            _relationOnly = relationOnly;
            _privateInputs = privateInputs;
            _ownerPoints = ownerPoints;
        }

        internal MySqlGraphMutationScope Frame { get; }
        private GraphModelDescriptor Definition => _binding.Descriptor;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Array.Clear(_relations);
            Frame.Execution.Release(checked(1L + _relations.Length));
        }

        internal static ObservedQueryInputs FromOwner(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphDirectQuery.PointRelation points,
            IReadOnlyList<MySqlGraphObservedRelation> relations
        ) => Create(frame, binding, MySqlGraphNativeReadDependency.FromPoints(points), relations, ownerPoints: points);

        internal static ObservedQueryInputs FromPrivate(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphNativeReadDependency.RowInputs inputs,
            IReadOnlyList<MySqlGraphObservedRelation> relations
        ) => Create(frame, binding, inputs.Dependency, relations, inputs);

        /// <summary>Borrows a genuine published population without manufacturing an unrelated source page.</summary>
        internal static ObservedQueryInputs FromRelation(
            MySqlGraphObservedRelation relation
        )
        {
            relation.RequireCurrent(relation.Frame, relation.Binding.Descriptor);
            relation.Frame.Execution.Retain(2);

            try
            {
                return new ObservedQueryInputs(relation.Frame, relation.Binding, default, [relation], relation);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(
                    MySqlGraphMutationCleanup.Release(
                        relation.Frame.Boundary,
                        relation.Frame.Execution,
                        2,
                        primary));

                throw;
            }
        }

        private static ObservedQueryInputs Create(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphNativeReadDependency dependency,
            IReadOnlyList<MySqlGraphObservedRelation> relations,
            MySqlGraphNativeReadDependency.RowInputs? privateInputs = null,
            MySqlGraphDirectQuery.PointRelation? ownerPoints = null
        )
        {
            dependency.RequireCurrent(frame, binding.Descriptor);
            frame.Execution.Retain(checked(1L + relations.Count));

            try
            {
                var result = new ObservedQueryInputs(
                    frame,
                    binding,
                    dependency,

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    relations.ToArray(),
                    privateInputs: privateInputs,
                    ownerPoints: ownerPoints);

                result.RequireCurrent();

                return result;
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(
                    MySqlGraphMutationCleanup.Release(
                        frame.Boundary,
                        frame.Execution,
                        checked(1L + relations.Count),
                        primary));

                throw;
            }
        }

        internal void RequireCurrent()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_relationOnly is null)
            {
                _base.RequireCurrent(Frame, Definition);
            }

            foreach (var relation in _relations)
            {
                relation.RequireCurrent(Frame, Definition);

                if (!ReferenceEquals(relation.Binding, _binding))
                {
                    throw Invalid("The observed query selected another captured Host binding envelope.");
                }
            }
        }

        internal void RequireCurrent(

            // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
            MySqlGraphMutationScope frame,

            // WHY: The definition is only checked against the observed query's own graph definition.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
            GraphModelDescriptor definition
        )
        {
            if (!ReferenceEquals(frame, Frame)
                || !ReferenceEquals(definition, Definition))
            {
                throw Invalid("The observed query belongs to another actual frame or graph definition.");
            }

            RequireCurrent();
        }

        internal void RequireQueryProvider(
            IQueryProvider provider
        )
        {
            RequireCurrent();

            if (_relationOnly is null)
            {
                _base.RequireQueryProvider(provider);
            }
            else if (!ReferenceEquals(
                provider,
                Frame.Lease.Context.GetService<IAsyncQueryProvider>()))
            {
                throw Invalid("The observed stage query belongs to another actual EF query provider.");
            }
        }

        /// <summary>Requires this exact published population among the captured finite query inputs.</summary>
        internal void RequireRelation(
            MySqlGraphObservedRelation relation
        )
        {
            RequireCurrent();

            if (_relations.All(candidate => !ReferenceEquals(candidate, relation)))
            {
                throw Invalid("The native query did not borrow this actual observed population.");
            }
        }

        /// <summary>
        /// Returns only the exact native row inputs captured together with these observed populations.
        /// </summary>
        internal MySqlGraphNativeReadDependency.RowInputs RequirePrivateInputs()
        {
            RequireCurrent();

            return _privateInputs
                ?? throw Invalid("The observed query did not capture native private-row comparison inputs.");
        }

        /// <summary>Requires the same actual owner page relation captured with these published populations.</summary>
        internal void RequireOwnerPoints(
            MySqlGraphDirectQuery.PointRelation points
        )
        {
            RequireCurrent();

            if (!ReferenceEquals(points, _ownerPoints))
            {
                throw Invalid("The observed scalar query selected another actual owner page relation.");
            }
        }

        /// <summary>Brackets actual query execution with the original observations of every borrowed purpose.</summary>
        internal async Task ObserveAsync(
            CancellationToken cancellationToken
        )
        {
            RequireCurrent();

            for (var index = 0; index < _relations.Length; index++)
            {
                var repeated = false;

                for (var previous = 0; previous < index; previous++)
                {
                    repeated |= ReferenceEquals(_relations[previous], _relations[index]);
                }

                if (!repeated)
                {
                    await _relations[index]
                        .ObserveCapturedAsync(cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            RequireCurrent();
        }
    }
}
