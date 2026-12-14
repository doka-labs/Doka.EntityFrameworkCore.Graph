namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Orders journal removal and installation around the native provider's migration operations.</summary>
internal sealed class MySqlGraphJournalMigrationsDiffer : IMigrationsModelDiffer
{
    private readonly IMySqlGraphJournalOperationFactory? _factory;
    private readonly IMigrationsModelDiffer _provider;

    private MySqlGraphJournalMigrationsDiffer(
        IMigrationsModelDiffer provider,
        IMySqlGraphJournalOperationFactory? factory
    )
    {
        _provider = provider;
        _factory = factory;
    }

    /// <inheritdoc />
    public bool HasDifferences(
        IRelationalModel? source,
        IRelationalModel? target
    ) => Mapping(source) != Mapping(target)
        || (_factory is not null && Owner(source) != Owner(target))
        || _provider.HasDifferences(source, target);

    /// <inheritdoc />
    public IReadOnlyList<MigrationOperation> GetDifferences(
        IRelationalModel? source,
        IRelationalModel? target
    )
    {
        var operations = MySqlGraphCascadeGuards.Apply(source, target, _provider.GetDifferences(source, target));
        var before = Mapping(source);
        var after = Mapping(target);
        var unchanged = before == after && (_factory is null || Owner(source) == Owner(target));

        if (unchanged
            && (before is null || operations.Count == 0))
        {
            return operations;
        }

        var previous = before is null
            ? null
            : MySqlGraphJournalDefinition.Parse(before);

        if (unchanged
            && previous is not null
            && !RequiresRebuild(operations, previous))
        {
            return operations;
        }

        // WHY: EF computes Down by reversing the models. Always remove the source's triggers before
        // touching their tables, then validate the finished target before installing its triggers.
        var builder = new MigrationBuilder(MySqlGraphOperationQualification.ProviderName);

        builder.Operations.AddRange(operations);

        if (previous is not null)
        {
            // WHY: Leading design-time guard operations must remain first. Only table operations
            // or provider SQL can touch the mapped objects before the target journal is installed.
            var firstChange = builder.Operations.FindIndex(static operation =>
                operation is ITableMigrationOperation or SqlOperation);

            var removal = new MigrationBuilder(MySqlGraphOperationQualification.ProviderName);
            Append(removal, previous, source, remove: true);
            builder.Operations.InsertRange(
                firstChange < 0
                    ? builder.Operations.Count
                    : firstChange,
                removal.Operations);
        }

        if (after is not null)
        {
            var next = before == after && previous is not null
                ? previous
                : MySqlGraphJournalDefinition.Parse(after);

            Append(builder, next, target, remove: false);
        }

        return builder.Operations;
    }

    /// <summary>Preserves the active provider differ and its lifetime, including existing decorators.</summary>
    internal static void Install(
        IServiceCollection services
    )
    {
        var key = typeof(MySqlGraphJournalMigrationsDiffer);

        if (services.Any(item => item.ServiceType == typeof(IMigrationsModelDiffer) && Equals(item.ServiceKey, key)))
        {
            return;
        }

        var original = services.Last(static item =>
            !item.IsKeyedService && item.ServiceType == typeof(IMigrationsModelDiffer));

        // WHY: Keep the original in DI so that it retains its disposal owner. The unkeyed wrapper must
        // remain last for subsequent provider and migration decorators in either registration order.
        var keyed = original switch
        {
            { ImplementationType: { } type } => ServiceDescriptor.DescribeKeyed(
                original.ServiceType,
                key,
                type,
                original.Lifetime),
            { ImplementationFactory: { } factory } => ServiceDescriptor.DescribeKeyed(
                original.ServiceType,
                key,
                (provider, _) => factory(provider),
                original.Lifetime),
            { ImplementationInstance: IMigrationsModelDiffer instance } => ServiceDescriptor.KeyedSingleton(
                key,
                instance),
            _ => throw new InvalidOperationException("The native migrations model differ has no implementation."),
        };

        services.Remove(original);
        services.Add(keyed);
        services.Add(
            ServiceDescriptor.Describe(
                original.ServiceType,
                provider => new MySqlGraphJournalMigrationsDiffer(
                    provider.GetRequiredKeyedService<IMigrationsModelDiffer>(key),
                    MySqlGraphJournalAdapter.Resolve(provider)),
                original.Lifetime));
    }

    private static string? Owner(
        IRelationalModel? model
    ) => model?.Model.FindAnnotation(MySqlGraphJournalDefinition.OwnerAnnotation)?.Value as string;

    private void Append(
        MigrationBuilder builder,
        MySqlGraphJournalDefinition definition,
        IRelationalModel? model,
        bool remove
    )
    {
        if (_factory is not null)
        {
            // WHY: Only an actual model difference can issue the trusted operation. Inspecting SQL
            // text would let arbitrary migration statements impersonate a journal installation.
            var owner = Owner(model) ?? throw new InvalidOperationException("The graph journal has no owner.");
            builder.Operations.Add(_factory.Create(definition, owner, remove));
        }
        else if (remove)
        {
            builder.RemoveGraphJournal(definition);
        }
        else
        {
            builder.InstallGraphJournal(definition);
        }
    }

    private static string? Mapping(
        IRelationalModel? model
    ) => model?.Model.FindAnnotation(MySqlGraphJournalDefinition.AnnotationName)
            ?.Value switch
        {
            null => null,
            string value => value,
            _ => throw new InvalidOperationException("The graph journal migration mapping must be a string."),
        };

    private static bool RequiresRebuild(
        IReadOnlyList<MigrationOperation> operations,
        MySqlGraphJournalDefinition mapping
    )
    {
        // WHY: The journal copies physical coordinate domains. A type or collation change can invalidate
        // those copies even when the names in both snapshots are identical.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < operations.Count; index++)
        {
            if (operations[index] is not ITableMigrationOperation operation)
            {
                continue;
            }

            var table = operation.Table;

            if (table != mapping.InstanceTable
                && table != mapping.NodeTable
                && table != mapping.EdgeTable)
            {
                continue;
            }

            if (operation is AlterTableOperation
                or DropTableOperation
                or RenameTableOperation
                or DropForeignKeyOperation
                or AddForeignKeyOperation
                or DropPrimaryKeyOperation)
            {
                return true;
            }

            var name = operation switch
            {
                ColumnOperation column => column.Name,
                DropColumnOperation drop => drop.Name,
                RenameColumnOperation rename => rename.Name,
                _ => null,
            };

            if (name is not null
                && IsCoordinate(mapping, table, name))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsCoordinate(
        MySqlGraphJournalDefinition mapping,
        string table,
        string name
    ) => table switch
    {
        _ when table == mapping.InstanceTable => name == mapping.InstanceKey,
        _ when table == mapping.NodeTable => name == mapping.NodeScope || name == mapping.NodeKey,
        _ => name == mapping.EdgeScope || name == mapping.Source || name == mapping.Target,
    };
}
