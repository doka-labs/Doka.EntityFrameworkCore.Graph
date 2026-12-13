namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Shares genuine temporary CREATE ownership and reverse cleanup on one borrowed native context.</summary>
internal sealed class MySqlGraphTemporaryWorkspace
{
    private readonly MySqlGraphWorksetContext _context;
    private readonly List<Table> _created;
    private bool _cleanupStarted;
    private bool _uncertainCreate;

    public MySqlGraphTemporaryWorkspace(
        MySqlGraphWorksetContext context
    )
    {
        _context = context;
        _created = [];
    }

    /// <summary>Uses the same definition-owned namespace for query and maintenance workspace roles.</summary>
    internal static string RoleAddress(
        MySqlGraphWorksetContext owner,
        string role
    )
    {
        if (role.Length is 0 or > 16
            || role.Any(character => !char.IsAsciiLetterOrDigit(character)
                && character != '_'))
        {
            throw new InvalidOperationException("A temporary workspace requires a finite internal ASCII role.");
        }

        return owner
            .Context
            .GetService<ISqlGenerationHelper>()
            .DelimitIdentifier(
                string.Concat(
                    "doka_g_",
                    GraphWorksetDescriptor
                        .Name(owner.WorkspaceIdentity)
                        .AsSpan("Doka.Graph.Workset.".Length, 40),
                    "_",
                    role));
    }

    /// <summary>Records ownership only from this exact nonsuppressed native CREATE completion.</summary>
    internal ValueTask<Table> CreateRoleAsync(
        string role,
        string columns,
        CancellationToken cancellationToken
    ) => CreateCoreAsync(role, columns, $$""" ({{columns}}) ENGINE=InnoDB ROW_FORMAT=DYNAMIC""", cancellationToken);

    /// <summary>Copies a closed native projection without reconstructing its inherited column type.</summary>
    internal ValueTask<Table> CreateProjectedRoleAsync(
        string role,
        string select,
        CancellationToken cancellationToken
    ) => CreateCoreAsync(role, select, $$""" ENGINE=InnoDB ROW_FORMAT=DYNAMIC AS {{select}}""", cancellationToken);

    /// <summary>Uses the qualified trigger target only for the current mutation's private event role.</summary>
    internal ValueTask<Table> CreateJournalEventsAsync(
        MySqlGraphMutationScope frame,
        MySqlGraphJournalLease journal,
        CancellationToken cancellationToken
    )
    {
        journal.Validate(frame);
        _context.RequireMutationOwner(frame, frame.Binding, cancellationToken);
        var declaration = MySqlGraphJournalSchema.TemporaryEvents(journal.Definition, frame.MarkerName);
        var drop = MySqlGraphJournalSchema.DropTemporaryEvents(frame.MarkerName);

        return CreateCoreAsync("doka_graph_changes", declaration, declaration, cancellationToken, drop);
    }

    private async ValueTask<Table> CreateCoreAsync(
        string role,
        string image,
        string declaration,
        CancellationToken cancellationToken,
        string? ownedDrop = null
    )
    {
        ObjectDisposedException.ThrowIf(_cleanupStarted, this);
        _context.Validate(cancellationToken);
        var address = ownedDrop is null
            ? RoleAddress(_context, role)
            : role;

        var created = new Table(this, address, image, ownedDrop ?? $"DROP TEMPORARY TABLE {address}");
        _created.EnsureCapacity(checked(_created.Count + 1));
        _uncertainCreate = true;
        await _context
            .ExecuteAsync(
                $$"""CREATE TEMPORARY TABLE {{address}}{{declaration}}""",
                null,
                _ =>
                {
                    _created.Add(created);
                    _uncertainCreate = false;
                },
                cancellationToken)
            .ConfigureAwait(false);

        _context.Validate(cancellationToken);

        return _created.Contains(created)
            ? created
            : throw new InvalidOperationException("The temporary CREATE has no genuine ownership receipt.");
    }

    /// <summary>Attempts every known owned DROP while retaining unknown completion as an abort requirement.</summary>
    internal async Task CleanupAsync(
        CancellationToken cleanupCancellationToken
    )
    {
        if (_cleanupStarted)
        {
            return;
        }

        _cleanupStarted = true;
        List<Exception> failures = [];

        for (var index = _created.Count - 1; index >= 0; index--)
        {
            try
            {
                await _context
                    .ExecuteCleanupAsync(
                        _created[index].DropSql,
                        null,
                        cleanupCancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception failure)
            {
                failures.Add(failure);
            }
        }

        _created.Clear();

        if (_uncertainCreate)
        {
            failures.Add(
                new GraphQueryException(
                    GraphQueryFailureReason.CleanupRequiresHostAbort,
                    "Temporary CREATE completion is unknown; the host must abort and discard this native session."));
        }

        if (failures.Count != 0)
        {
            throw new AggregateException(failures);
        }
    }

    /// <summary>Borrows a genuinely created table address, without asserting its shape or row contents.</summary>
    internal sealed class Table
    {
        private readonly string _columns;
        private readonly MySqlGraphTemporaryWorkspace _owner;

        internal Table(
            MySqlGraphTemporaryWorkspace owner,
            string address,
            string columns,
            string dropSql
        )
        {
            _owner = owner;
            Address = address;
            DropSql = dropSql;
            _columns = columns;
        }

        internal string Address { get; }
        internal string DropSql { get; }

        /// <summary>Requires the exact live owner before copying or reading its operation-local rows.</summary>
        internal void RequireCurrent(
            MySqlGraphMutationScope frame,
            GraphBinding binding
        )
        {
            ObjectDisposedException.ThrowIf(_owner._cleanupStarted || !_owner._created.Contains(this), _owner);

            _owner._context.RequireMutationOwner(frame, binding, CancellationToken.None);
        }

        /// <summary>Requires the exact column image recorded by this genuine CREATE completion.</summary>
        internal void RequireColumns(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            string expectedColumns
        )
        {
            RequireCurrent(frame, binding);

            if (!StringComparer.Ordinal.Equals(_columns, expectedColumns))
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    "The owned temporary table differs from the exact qualified CREATE column image.");
            }
        }
    }
}
