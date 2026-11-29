namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Closes one comparison-class statement over a genuine protected physical parent and bound input.</summary>
internal sealed class MySqlGraphOwnerImageClassInsert : IDisposable
{
    internal const string ClassAlias = "ImageClass";
    internal const string AttemptAlias = "ImageAttempt";
    internal const string AgreementAlias = "ImageInputAgrees";
    private readonly MySqlGraphNativeColumnFacts.ComparisonDomain _domain;
    private readonly MySqlGraphOwnerImageInput _input;

    private readonly MySqlGraphPhysicalSource.Page _page;

    // WHY: The field keyword would drop readonly; a get-only class property gets a mutable backing field.
    // ReSharper disable once ReplaceWithFieldKeyword
    private readonly IReadOnlyList<MySqlGraphParameter> _parameterView;
    private readonly MySqlGraphParameter[] _parameters;
    private readonly MySqlGraphNativeReadDependency.RowInputs _parentInputs;

    private readonly long _retained;

    // WHY: The field keyword would drop readonly; a get-only class property gets a mutable backing field.
    // ReSharper disable once ReplaceWithFieldKeyword
    private readonly string _sql;
    private bool _disposed;

    private MySqlGraphOwnerImageClassInsert(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphSourceDescriptor parent,
        MySqlGraphPhysicalSource.Page page,
        MySqlGraphNativeReadDependency.RowInputs parentInputs,
        MySqlGraphNativeColumnFacts.ComparisonDomain domain,
        MySqlGraphOwnerImageInput input,
        long attempt,
        MySqlGraphParameter[] parameters,
        string sql,
        long retained
    )
    {
        Frame = frame;
        Binding = binding;
        Parent = parent;
        Attempt = attempt;
        _domain = domain;
        _input = input;
        _page = page;
        _parentInputs = parentInputs;
        _parameters = parameters;
        _parameterView = Array.AsReadOnly(parameters);
        _sql = sql;
        _retained = retained;
    }

    private MySqlGraphMutationScope Frame { get; }
    private GraphBinding Binding { get; }
    private GraphModelDescriptor Definition => Binding.Descriptor;
    internal GraphSourceDescriptor Parent { get; }
    internal GraphSourceDescriptor Source => _input.Source;
    internal GraphRoleDescriptor OwnerRole => _input.OwnerRole;
    internal long Attempt { get; }

    internal string Sql
    {
        get
        {
            RequireCurrent();

            return _sql;
        }
    }

    internal IReadOnlyList<MySqlGraphParameter> Parameters
    {
        get
        {
            RequireCurrent();

            return _parameterView;
        }
    }

    /// <summary>Borrows the actual physical parent without upgrading it to Graph SourceRead membership.</summary>
    internal MySqlGraphNativeReadDependency ParentDependency
    {
        get
        {
            RequireCurrent();

            return _parentInputs.Dependency;
        }
    }

    /// <summary>Releases statement metadata only; the caller retains its parent page, input and namespace.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Array.Clear(_parameters);
        Frame.Execution.Release(_retained);
    }

    /// <summary>Uses only the real dictionary; other contexts retain their separate original route.</summary>
    internal static MySqlGraphOwnerImageClassInsert Create(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        MySqlGraphPhysicalSource.Page page,
        int ordinal,
        MySqlGraphOwnerImageInput input,
        MySqlGraphNativeColumnFacts.ComparisonDomain domain,
        long attempt,
        CancellationToken cancellationToken
    )
    {
        frame.Validate(cancellationToken);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(attempt);
        input.RequireCurrent(frame, binding, input.Source, input.OwnerRole);
        domain.RequireCurrent(frame, binding, input.Source, input.OwnerRole);

        if (domain.Route(input) is not MySqlGraphNativeColumnFacts.ComparisonRoute.Dictionary
            || domain.Table is not { } table)
        {
            throw Invalid("This class statement requires its actual qualified dictionary comparison route.");
        }

        var chain = GraphSourceScope.Resolve(binding.Descriptor, input.Source);
        var parent = chain.Count > 1
            ? chain[1]
            : throw Invalid("The opaque input has no actual declared parent source.");

        var primary = parent.Metadata.FindPrimaryKey()
            ?? throw Invalid("The physical image parent has no complete declared locator.");

        var retained = checked(4L + primary.Properties.Count);
        frame.Execution.Retain(retained);

        try
        {
            var rows = MySqlGraphNativeReadDependency.ObservePhysicalParentRow(frame, binding, parent, page, ordinal);
            var sequence = binding.Descriptor.Workset.ObservedOperationalFields()
                .Sequence;

            var parameters = new[]
            {
                new("imageAttempt", sequence.GetRelationalTypeMapping(), attempt, false),
                domain.Parameter(input, "imageInput"),
            };

            var helper = binding.Context.GetService<ISqlGenerationHelper>();
            var sql = $$"""
                INSERT INTO {{table.Address}} ({{domain.SequenceColumn}},{{domain.InputColumn}})
                VALUES (@imageAttempt,@imageInput)
                ON DUPLICATE KEY UPDATE {{domain.SequenceColumn}}={{domain.SequenceColumn}}
                RETURNING {{domain.SequenceColumn}} AS {{helper.DelimitIdentifier(ClassAlias)}},
                    @imageAttempt AS {{helper.DelimitIdentifier(AttemptAlias)}},
                    ({{domain.InputColumn}} <=> @imageInput) AS {{helper.DelimitIdentifier(AgreementAlias)}}
                """;

            var insert = new MySqlGraphOwnerImageClassInsert(
                frame,
                binding,
                parent,
                page,
                rows,
                domain,
                input,
                attempt,
                parameters,
                sql,
                retained);

            insert.RequireCurrent();

            return insert;
        }
        catch (Exception primaryFailure)
        {
            GraphReadCleanup.Throw(
                MySqlGraphMutationCleanup.Release(
                    frame.Boundary,
                    frame.Execution,
                    retained,
                    primaryFailure));

            throw;
        }
    }

    /// <summary>Validates all borrowed owners before native binding, callbacks, EOF and cleanup.</summary>
    internal void RequireCurrent()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Frame.Validate(CancellationToken.None);
        _page.RequireOwner(_page.Range, Frame);
        _parentInputs.RequireCurrent(Frame, Definition);
        _input.RequireCurrent(Frame, Binding, Source, OwnerRole);
        _domain.RequireCurrent(Frame, Binding, Source, OwnerRole);

        if (!ReferenceEquals(_page.Range.Table.Metadata, Parent.Metadata)
            || _domain.Route(_input) is not MySqlGraphNativeColumnFacts.ComparisonRoute.Dictionary)
        {
            throw Invalid("The class statement lost its actual protected parent or qualified comparison domain.");
        }
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
