namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Derives the same ownership predicates for migrations and runtime trigger checks.</summary>
internal static class MySqlGraphCascadeGuards
{
    internal static bool Selected(
        IReadOnlyModel model
    ) => GraphAdjacencyDescriptor.OriginalDelete(model, MySqlGraphOperationQualification.ProviderName) is DeleteBehavior
        .Restrict;

    /// <summary>Removes source guards before the first DDL change and installs target guards last.</summary>
    internal static IReadOnlyList<MigrationOperation> Apply(
        IRelationalModel? source,
        IRelationalModel? target,
        IReadOnlyList<MigrationOperation> operations
    )
    {
        if (operations.Count == 0)
        {
            return operations;
        }

        var before = Guards(source?.Model);
        var after = Guards(target?.Model);

        if (before.SequenceEqual(after))
        {
            return operations;
        }

        var builder = new MigrationBuilder(MySqlGraphOperationQualification.ProviderName);
        builder.Operations.AddRange(operations);
        var index = builder.Operations.FindIndex(static op => op is ITableMigrationOperation or SqlOperation);

        if (index < 0)
        {
            return operations;
        }

        // WHY: Stable trigger identities survive unrelated migrations without DDL or a protection gap.
        foreach (var guard in before.Except(after))
        {
            builder.Operations.Insert(index++, new SqlOperation { Sql = $"DROP TRIGGER `{guard.Name}`" });
        }

        foreach (var guard in after.Except(before))
        {
            builder.Sql(
                $"CREATE TRIGGER `{guard.Name}` BEFORE DELETE ON {Quote(guard.Table)} FOR EACH ROW {guard.Body}");
        }

        return builder.Operations;
    }

    private static List<Guard> Guards(
        IModel? model
    )
    {
        if (model is null
            || !Selected(model))
        {
            return [];
        }

        List<Guard> result = [];

        foreach (var entity in model.GetEntityTypes())
        {
            if (entity.FindAnnotation(GraphAdjacencyDescriptor.AnnotationName) is not null)
            {
                AddGuards(entity, result);
            }
        }

        return result;
    }

    /// <summary>Returns the cleanup statements that must exist for one physical witness.</summary>
    internal static void AddGuards(
        IEntityType owner,
        List<Guard> result,
        HashSet<IForeignKey>? relationships = null
    )
    {
        foreach (var original in owner.GetForeignKeys())
        {
            var edge = original.PrincipalEntityType;

            if (original.DeleteBehavior is not DeleteBehavior.Restrict
                || edge.FindAnnotation(GraphAdjacencyDescriptor.AnnotationName) is not null)
            {
                continue;
            }

            relationships?.Add(original);
            var table = Quote(TableName(owner));
            var edgeTable = TableName(edge);
            result.Add(new Guard(edgeTable, $"DELETE FROM {table} WHERE {Match(original, "", "OLD.")}"));

            // WHY: MySQL does not fire edge triggers for native cascades. Remove the affected
            // witnesses directly before a parent delete, while the original rows still exist.
            // One statement per relationship keeps composite keys intact and permits index probes.
            var join = Match(original, "dg_w.", "dg_e.");

            foreach (var cascade in edge.GetForeignKeys())
            {
                if (cascade.DeleteBehavior is not DeleteBehavior.Cascade)
                {
                    continue;
                }

                relationships?.Add(cascade);
                var filter = Match(cascade, "dg_e.", "OLD.");
                var body = $"DELETE dg_w FROM {table} dg_w JOIN {Quote(edgeTable)} dg_e ON {join} WHERE {filter}";
                result.Add(new Guard(TableName(cascade.PrincipalEntityType), body));
            }
        }
    }

    private static string Match(
        IForeignKey foreign,
        string dependent,
        string principal
    )
    {
        var table = StoreObjectIdentifier.Table(TableName(foreign.DeclaringEntityType));
        var parent = StoreObjectIdentifier.Table(TableName(foreign.PrincipalEntityType));
        var terms = new string[foreign.Properties.Count];

        for (var index = 0; index < terms.Length; index++)
        {
            var left = Quote(
                foreign
                    .Properties[index]
                    .GetColumnName(table));

            var right = Quote(
                foreign
                    .PrincipalKey
                    .Properties[index]
                    .GetColumnName(parent));

            terms[index] = $"{dependent}{left}={principal}{right}";
        }

        return string.Join(" AND ", terms);
    }

    private static string TableName(
        IEntityType entity
    ) => entity.GetSchema() is null && entity.GetTableName() is { } name
        ? name
        : throw Unsupported();

    private static string Quote(
        string? value
    ) => !string.IsNullOrEmpty(value) && value.All(static c => char.IsAsciiLetterOrDigit(c) || c == '_')
        ? $"`{value}`"
        : throw Unsupported();

    private static GraphMappingException Unsupported() => new(
        GraphMappingFailureReason.NativeFacetUnsupported,
        "MySQL adjacency guards require unqualified ASCII table and column names with letters, digits or underscores.");

    internal sealed record Guard(
        string Table,
        string Body
    )
    {
        internal string Name => "dg_delete_" + Digest(Table + ":" + Body)[..40];

        internal static string Digest(
            string text
        ) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }
}
