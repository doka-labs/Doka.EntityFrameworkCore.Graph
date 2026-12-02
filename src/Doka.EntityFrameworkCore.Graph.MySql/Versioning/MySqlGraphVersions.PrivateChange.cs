namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class MySqlGraphVersions
{
    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Captures an actual private physical predecessor before source participation can change.</summary>
    internal static async ValueTask<PrivateChange> PreparePrivateChangeAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphWriteProtection.ProtectedRow before,
        CancellationToken cancellationToken
    )
    {
        PrivateChange? result = null;
        if (before.Source.PrivateProofs is null)
        {
            return new PrivateChange(protection, before, null, null, null, null);
        }

        try
        {
            await UsePrivateAsync(
                    protection,
                    before,
                    (binding, table, _, current, operationCancellationToken) =>
                    {
                        protection.Frame.Execution.Checkpoint(operationCancellationToken);

                        if (current is null)
                        {
                            throw Invalid("A participating before-owner has no initialized actual private proof.");
                        }

                        var address = binding
                            .Address
                            .Select(property =>
                                (object?)current
                                    .ReadProviderOperand(0, property)
                                    .Snapshot(protection.Frame))
                            .ToArray();

                        result = new PrivateChange(
                            protection,
                            before,
                            binding,
                            table,
                            new MySqlGraphPhysicalSource.PointGroup(address),
                            binding.Components
                                .ToDictionary(
                                    property => property,
                                    property => current.Value(0, property) is Guid stamp
                                        ? stamp
                                        : throw Invalid(
                                            "A private predecessor must contain its actual opaque Guid stamp.")));

                        return Task.CompletedTask;
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            var cleanup = GraphReadCleanup.Capture(result, null);
            GraphReadCleanup.Throw(
                cleanup is null
                    ? primary
                    : MySqlGraphMutationCleanup.Append(protection.Frame.Boundary, primary, cleanup));

            throw;
        }

        return result ?? throw Invalid("The actual private predecessor capture did not complete.");
    }

    /// <summary>Owns only native replay coordinates; no arbitrary logical key or CLR equality can mint it.</summary>
    internal sealed class PrivateChange : IDisposable
    {
        private readonly MySqlGraphWriteProtection.ProtectedRow _before;
        private readonly GraphPrivateProofSchema.Binding? _binding;
        private readonly MySqlGraphPhysicalSource.PointGroup? _point;
        private readonly MySqlGraphWriteProtection _protection;
        private readonly long _retained;
        private readonly IReadOnlyDictionary<IProperty, Guid>? _stamps;
        private readonly MySqlGraphMutationTable? _table;
        private bool _applied;
        private bool _disposed;

        internal PrivateChange(
            MySqlGraphWriteProtection protection,
            MySqlGraphWriteProtection.ProtectedRow before,
            GraphPrivateProofSchema.Binding? binding,
            MySqlGraphMutationTable? table,
            MySqlGraphPhysicalSource.PointGroup? point,
            IReadOnlyDictionary<IProperty, Guid>? stamps
        )
        {
            _protection = protection;
            _before = before;
            _binding = binding;
            _table = table;
            _point = point;
            _stamps = stamps;
            _retained = checked(1L + (point?.Forward.Count ?? 0) + (stamps?.Count ?? 0));
            protection.Frame.Execution.Retain(_retained);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _protection.Frame.Execution.Release(_retained);
        }

        internal async Task ApplyAsync(
            MySqlGraphWriteProtection.ProtectedRow? after,
            CancellationToken cancellationToken,
            bool changed = true
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _protection.Frame.Validate(cancellationToken);
            if (_applied)
            {
                throw Invalid("A captured private predecessor can be consumed only once.");
            }

            _applied = true;
            if (changed)
            {
                await VerifyMappedSourceAsync(_protection, _before, after, cancellationToken)
                    .ConfigureAwait(false);
            }
            else if (after is not null)
            {
                foreach (var role in _before.Source.Roles.Where(role =>
                    role.Kind is GraphRoleKind.Version or GraphRoleKind.Incarnation))
                {
                    var property = role.Properties.Single()
                        .Metadata;

                    if (!await SameMappedAsync(
                            _protection,
                            property,
                            _before.NativeValue(property),
                            after.NativeValue(property),
                            cancellationToken)
                        .ConfigureAwait(false))
                    {
                        throw Invalid("An unchanged surviving original changed its mapped optimistic proof.");
                    }
                }
            }

            if (_binding is { } binding
                && _table is { } table
                && _point is { } point)
            {
                if (after is null)
                {
                    await DeletePrivateAsync(_protection, binding, table, point, cancellationToken)
                        .ConfigureAwait(false);
                }
                else if (changed)
                {
                    if (!ReferenceEquals(_before.Source, after.Source))
                    {
                        throw Invalid("The surviving private proof changed its declared original owner.");
                    }

                    await WritePrivateAsync(
                            _protection,
                            binding,
                            table,
                            point,
                            null,
                            initialize: false,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
                else
                {
                    using var scope = _protection.BorrowVersionScope();
                    using var stored = scope.OpenProofSource(binding);
                    using var current = await stored
                        .ReadGroupsAsync([point], cancellationToken)
                        .ConfigureAwait(false);

                    if (current is not { Count: 1 })
                    {
                        throw Invalid("An unchanged surviving original lost its actual private proof owner.");
                    }

                    foreach (var (property, stamp) in _stamps
                        ?? throw Invalid("The captured private predecessor stamps are absent."))
                    {
                        if (current.Value(0, property) is not Guid actual
                            || actual != stamp)
                        {
                            throw Invalid("An unchanged surviving original changed its private optimistic proof.");
                        }
                    }
                }
            }
        }
    }
}
