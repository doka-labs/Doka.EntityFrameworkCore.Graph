namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphNativeColumnFacts
{
    /// <summary>Distinguishes proven dictionary comparison from the unchanged original parameter predicate.</summary>
    internal enum ComparisonRoute { OriginalParameter, Dictionary }

    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    /// <summary>Qualifies input storage without lending source-copy or row participation authority.</summary>
    internal sealed partial class ComparisonDomain : IDisposable
    {
        private readonly GraphBinding _binding;
        private readonly ProtectedColumns _columns;
        private readonly string _declaration;
        private readonly MySqlGraphMutationScope _frame;
        private readonly Profile _profile;
        private readonly IProperty _property;
        private readonly GraphRoleDescriptor _role;
        private readonly GraphSourceDescriptor _source;
        private bool _disposed;

        private ComparisonDomain(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphOwnerImageInput first,
            ProtectedColumns columns,
            Profile profile,
            string declaration
        )
        {
            _frame = frame;
            _binding = binding;
            _source = first.Source;
            _role = first.OwnerRole;
            _property = first.Property;
            _columns = columns;
            _profile = profile;
            _declaration = declaration;
        }

        /// <summary>Gets only the genuinely created dictionary; original predicates need no scratch table.</summary>
        internal MySqlGraphTemporaryWorkspace.Table? Table { get; private set; }

        internal string SequenceColumn => _binding
            .Context
            .GetService<ISqlGenerationHelper>()
            .DelimitIdentifier("Sequence");

        internal string InputColumn => _binding
            .Context
            .GetService<ISqlGenerationHelper>()
            .DelimitIdentifier("Input");

        /// <summary>Revokes this borrowed schema plan; workspace cleanup retains native table ownership.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _frame.Execution.Release(2);
        }

        /// <summary>Creates one fixed comparison profile from an actual bound input and fresh child facts.</summary>
        internal static async ValueTask<ComparisonDomain> CreateTemporaryAsync(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphOwnerImageInput firstInput,
            ProtectedColumns childColumns,
            MySqlGraphTemporaryWorkspace workspace,
            string role,
            CancellationToken cancellationToken
        )
        {
            RequireDefinition(frame, binding, cancellationToken);
            firstInput.RequireCurrent(frame, binding, firstInput.Source, firstInput.OwnerRole);
            var child = childColumns.RequireSource(frame, binding.Descriptor, firstInput.Source, firstInput.Property);
            frame.Execution.Retain(2);
            ComparisonDomain? domain = null;
            try
            {
                var profile = Classify(frame, firstInput, child);
                if (profile is not Profile.Original
                    && !(await frame
                            .GetRuntimeFactsAsync(cancellationToken)
                            .ConfigureAwait(false))
                        .Capabilities.SupportsNativeInputDictionary)
                {
                    profile = Profile.Original;
                }

                var declaration = Declaration(profile, child, binding.Context.GetService<ISqlGenerationHelper>());
                domain = new ComparisonDomain(frame, binding, firstInput, childColumns, profile, declaration);
                if (profile is not Profile.Original)
                {
                    domain.Table = await workspace
                        .CreateRoleAsync(role, declaration, cancellationToken)
                        .ConfigureAwait(false);

                    domain.RequireCurrent(frame, binding, firstInput.Source, firstInput.OwnerRole);
                    using var observation = frame.BeginNativeScalarObservation(cancellationToken);
                    var reader = new MySqlGraphNativeMetadataReader(frame);
                    await domain
                        .RequireNativeSchemaAsync(reader, child, cancellationToken)
                        .ConfigureAwait(false);

                    observation.RequireScalarCurrent(frame, cancellationToken);
                }

                firstInput.RequireCurrent(frame, binding, firstInput.Source, firstInput.OwnerRole);
                domain.RequireCurrent(frame, binding, firstInput.Source, firstInput.OwnerRole);

                return domain;
            }
            catch (Exception primary)
            {
                if (domain is null)
                {
                    GraphReadCleanup.Throw(
                        MySqlGraphMutationCleanup.Release(
                            frame.Boundary,
                            frame.Execution,
                            2,
                            primary));
                }
                else
                {
                    var cleanup = GraphReadCleanup.Capture(domain, null);
                    GraphReadCleanup.Throw(
                        cleanup is null
                            ? primary
                            : MySqlGraphMutationCleanup.Append(frame.Boundary, primary, cleanup));
                }

                throw;
            }
        }

        /// <summary>Rechecks every actual input; an unproved context stays on its original parameter route.</summary>
        internal ComparisonRoute Route(
            MySqlGraphOwnerImageInput input
        )
        {
            RequireInput(input);
            if (Table is null)
            {
                return ComparisonRoute.OriginalParameter;
            }

            var child = _columns.RequireSource(_frame, _binding.Descriptor, _source, _property);

            return Classify(_frame, input, child) == _profile
                ? ComparisonRoute.Dictionary
                : ComparisonRoute.OriginalParameter;
        }

        /// <summary>Replays the original bound native facets and value for either comparison route.</summary>
        internal MySqlGraphParameter Parameter(
            MySqlGraphOwnerImageInput input,
            string name
        )
        {
            RequireInput(input);

            return input.Parameter(name);
        }

        internal void RequireCurrent(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphSourceDescriptor source,

            // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
            GraphRoleDescriptor role
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!ReferenceEquals(frame, _frame)
                || !ReferenceEquals(binding, _binding)
                || !ReferenceEquals(source, _source)
                || !ReferenceEquals(role, _role))
            {
                throw Invariant("The comparison domain belongs to another actual frame or owner occurrence.");
            }

            RequireDefinition(frame, binding, CancellationToken.None);
            _ = _columns.RequireSource(frame, binding.Descriptor, source, _property);
            Table?.RequireColumns(frame, binding, _declaration);
        }

        private void RequireInput(
            MySqlGraphOwnerImageInput input
        )
        {
            RequireCurrent(_frame, _binding, _source, _role);
            input.RequireCurrent(_frame, _binding, _source, _role);
            if (!ReferenceEquals(input.Property, _property))
            {
                throw Invariant("The captured input belongs to another actual scalar owner field.");
            }
        }

        private enum Profile { Original, Text, Binary, Decimal }
    }
}
