namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Binds actual proof storage and native reads without granting a Host-save or lifetime permit.</summary>
internal static partial class MySqlGraphHostProofStore
{
    /// <summary>Resolves one actual selected owner and snapshots its canonical domain without native IO.</summary>
    internal static Domain Bind(
        GraphBinding binding,
        GraphHostReadProofDescriptor proof,
        GraphInstanceKey domainKey
    )
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(proof);
        ArgumentNullException.ThrowIfNull(domainKey);
        binding.ValidateReferenceAddress();

        if (binding.Descriptor.HostReadProofs.All(candidate => !ReferenceEquals(candidate, proof))
            || proof.DomainKeyType != binding.Descriptor.GraphKeyType
            || !proof.DomainKeyType.IsInstanceOfType(domainKey.UntypedValue))
        {
            throw new ArgumentException("A proof binding requires its actual definition, descriptor and typed domain.");
        }

        return new Domain(
            binding,
            proof,
            GraphInstanceKey.FromTracked(
                binding.Descriptor.GraphKeyType,
                CaptureDomain(binding, proof, domainKey.UntypedValue)));
    }

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Uses the sole mapped key constructor for a complete frozen canonical component projection.</summary>
    internal static object ComposeDomain(
        GraphKeyDescriptor shape,
        IReadOnlyList<object?> values
    ) => MySqlGraphProjection.Compose(shape, values);

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static Component ResolveOwner(
        Domain request,
        GraphHostReadProofComponentDescriptor? component,
        string privateProperty
    )
    {
        if (component?.HostRole is { } role
            && request.Proof.OwnerSource is { } owner)
        {
            if (role.Properties.Count != 1)
            {
                throw Invariant("A selected Host proof component lost its mapped scalar property.");
            }

            var range = Range.ForKey(request, owner.Metadata, owner.GraphKey);

            return new Component(
                range,
                role.Properties[0].Metadata,
                MySqlGraphSourceQuery.Root(
                    request.Binding.Context,
                    owner,
                    request.DomainKey));
        }

        if (component?.PrivateProofs is null)
        {
            throw Invariant("A selected Host-read proof component has no existing storage owner.");
        }

        var descriptor = request.Binding.Descriptor;
        var metadata = request.Binding.Context.Model.FindEntityType(
                GraphConstraintReconciler.ProofEntityName(descriptor.Identity, component.SourcePath))
            ?? throw Invariant("A selected private proof owner has no actual mapped storage.");

        var primary = metadata.FindPrimaryKey()
            ?? throw Invariant("A private proof owner has no complete mapped address.");

        object?[] coordinates;

        if (descriptor.FixedInstanceKey is not null)
        {
            coordinates = [request.DomainKey.UntypedValue];
        }
        else
        {
            var source = component.SourcePath is { } path
                ? descriptor.Sources.Single(source => source.Path == path)
                : descriptor.Sources.First(source => source.Kind is GraphSourceKind.Instance);

            var graphKey = source.GraphKey
                ?? throw Invariant("A private proof owner lost its complete canonical graph address.");

            coordinates = MySqlGraphProjection.Split(graphKey, request.DomainKey);
        }

        if (primary.Properties.Count != coordinates.Length)
        {
            throw Invariant("An instance proof address differs from its complete canonical coordinate tuple.");
        }

        var values = new Dictionary<IProperty, object?>();

        for (var index = 0; index < coordinates.Length; index++)
        {
            var property = primary.Properties[index];

            if (property.Name != "GraphAddress" + index.ToString(CultureInfo.InvariantCulture))
            {
                throw Invariant("An instance proof lost its actual ordered GraphAddress primary tuple.");
            }

            values.Add(property, Snapshot(property, coordinates[index]));
        }

        var privateRange = new Range(request.Binding, metadata, values);
        var privateRoot = MySqlGraphSourceQuery.Root(request.Binding.Context, metadata);
        privateRoot = MySqlGraphSourceQuery.Addresses(
            privateRoot,
            primary.Properties,

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            [new MySqlGraphCandidate(values.Values.ToArray())]);

        var selected = metadata.FindProperty(privateProperty)
            ?? throw Invariant("A selected private proof component is absent from its actual owner.");

        return new Component(privateRange, selected, privateRoot);
    }

    /// <summary>Anchors complete retained tuples on the actual table using each original mapped parameter.</summary>
    internal static async ValueTask<bool> SameOwnerAsync(
        MySqlGraphMutationScope scope,
        OwnerAddress first,
        OwnerAddress second,
        CancellationToken cancellationToken
    )
    {
        // WHY: Native equality callbacks must not admit effects or lifecycle changes while
        // original owner tuples, native results and the Host cleanup owner are still in use.
        using var nativeObservation = scope.BeginNativeScalarObservation(cancellationToken);

        if (!StringComparer.Ordinal.Equals(first.Database, second.Database)
            || !StringComparer.Ordinal.Equals(first.Store.Name, second.Store.Name)
            || first.Properties.Count != second.Properties.Count)
        {
            return false;
        }

        var owner = ReferenceEquals(second.Metadata.Model, scope.Lease.Context.Model)
            ? second
            : first;

        if (!ReferenceEquals(owner.Metadata.Model, scope.Lease.Context.Model))
        {
            throw new ArgumentException("Native owner comparison requires a current actual model binding.");
        }

        var table = new MySqlGraphMutationTable(owner.Metadata, scope.Lease.Context.GetService<ISqlGenerationHelper>());
        List<MySqlGraphParameter> parameters = [];
        var clauses = new List<string>(first.Properties.Count * 2);
        AppendOwnerTuple(table, owner.Properties, first, parameters, clauses);
        AppendOwnerTuple(table, owner.Properties, second, parameters, clauses);
        var index = await MySqlGraphNativeIndexQualification
            .QualifyIndexForScalarAsync(
                scope,
                table,
                owner.Properties,
                nativeObservation,
                cancellationToken)
            .ConfigureAwait(false);

        return await ReadOwnerMatchAsync(
                scope,
                table,
                index,
                parameters,
                clauses,
                nativeObservation,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Reads one native complete-owner match and closes its reader before releasing the scalar loan.</summary>
    private static async ValueTask<bool> ReadOwnerMatchAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        string index,
        List<MySqlGraphParameter> parameters,
        List<string> clauses,
        MySqlGraphMutationScope.NativeObservation observation,
        CancellationToken cancellationToken
    )
    {
        var addressSql = table.Address;
        var identifierSql = scope
            .Lease
            .Context
            .GetService<ISqlGenerationHelper>()
            .DelimitIdentifier(index);

        var predicateSql = string.Join(" AND ", clauses);
        var sql = $$"""
            SELECT 1 FROM {{addressSql}} FORCE INDEX ({{identifierSql}}) WHERE {{predicateSql}}
             FOR UPDATE
            """;

        RelationalDataReader? reader = null;
        Exception? failure = null;
        var matched = false;

        try
        {
            var dispatched = await MySqlGraphCommand
                .ReadProtectionAsync(
                    scope.Lease,
                    scope.Execution,
                    sql,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            reader = dispatched.Reader;
            var native = dispatched.NativeReader
                ?? throw Invariant("The complete-owner match has no original native scalar result.");

            matched = await native
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false);

            if (matched)
            {
                scope.Execution.AcquireTransition();

                if (await native
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    throw Invariant("A complete-owner match returned more than one physical tuple.");
                }
            }

            observation.RequireScalarCurrent(scope, cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(scope.Boundary, reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        observation.RequireScalarCurrent(scope, cancellationToken);

        return matched;
    }

    private static void AppendOwnerTuple(
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> targetProperties,
        OwnerAddress address,
        List<MySqlGraphParameter> parameters,
        List<string> clauses
    )
    {
        if (targetProperties.Count != address.Properties.Count)
        {
            throw Invariant("A retained physical owner omitted a complete mapped coordinate.");
        }

        var values = address.Values;
        var selected = new HashSet<IProperty>(ReferenceEqualityComparer.Instance);

        for (var index = 0; index < address.Properties.Count; index++)
        {
            var property = address.Properties[index];
            var column = property.GetColumnName(address.Store)
                ?? throw Invariant("A retained physical owner lost a complete mapped column.");

            var target = targetProperties.SingleOrDefault(candidate =>
                    candidate.GetColumnName(table.Store) == column)
                ?? throw Invariant("Retained owners have incompatible complete physical coordinate tuples.");

            // WHY: Repeating one retained column must not substitute for another PK coordinate.
            if (!selected.Add(target))
            {
                throw Invariant("A retained physical owner repeats a mapped coordinate.");
            }

            var name = "identity" + parameters.Count.ToString(CultureInfo.InvariantCulture);
            parameters.Add(
                new MySqlGraphParameter(
                    name,
                    property.GetRelationalTypeMapping(),
                    Snapshot(property, values[index]),
                    property.IsNullable));

            clauses.Add($$"""({{table.Column(target)}} <=> @{{name}})""");
        }
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    internal static object CaptureDomain(
        GraphBinding binding,
        GraphHostReadProofDescriptor proof,
        object value
    )
    {
        var shape = DomainShape(binding, proof);

        if (shape is null)
        {
            return Snapshot(FixedDomainProperty(binding), value)
                ?? throw Invariant("A required fixed Host domain cannot be null.");
        }

        var components = MySqlGraphProjection.Split(shape, value);

        return ComposeDomain(shape, components);
    }

    private static GraphKeyDescriptor? DomainShape(
        GraphBinding binding,
        GraphHostReadProofDescriptor proof
    )
    {
        var shape = proof.OwnerSource?.GraphKey;

        if (shape is null)
        {
            // WHY: Use the first available declared graph key to bind this proof owner's domain shape.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < binding.Descriptor.Sources.Count; index++)
            {
                if (binding.Descriptor.Sources[index].GraphKey is { } candidate)
                {
                    // WHY: Only the common canonical split/constructor is used here. No
                    // first-branch literal, physical facet or ownership policy is selected.
                    shape = candidate;
                    break;
                }
            }
        }

        return shape;
    }

    private static IProperty FixedDomainProperty(
        GraphBinding binding
    ) => binding
            .Context
            .Model
            .FindEntityType(
                GraphConstraintReconciler.ProofEntityName(binding.Descriptor.Identity, null))
            ?.FindProperty("GraphAddress0")
        ?? throw Invariant("A fixed Host domain has no actual private scalar address mapping.");

    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    internal static object? Snapshot(
        IProperty property,
        object? value
    ) => MySqlGraphProjection.Snapshot(property, value);

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    /// <summary>Retains one actual native owner read with defensive scalar snapshots.</summary>
    internal sealed class CurrentComponent
    {
        // WHY: The field keyword would drop readonly; a get-only class property gets a mutable backing field.
        // ReSharper disable once ReplaceWithFieldKeyword
        private readonly object? _value;

        // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
        // object.
        internal CurrentComponent(
            OwnerAddress owner,
            IProperty property,
            object? value
        )
        {
            Owner = owner;
            Property = property;
            _value = Snapshot(property, value);
        }

        internal OwnerAddress Owner { get; }

        internal IProperty Property { get; }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal object? Value => Snapshot(Property, _value);
    }

    /// <summary>Reports native predecessor equality separately from actual locked row absence.</summary>
    internal sealed record CurrentComparison(
        CurrentComponent? Current,
        bool Matches
    );
}
