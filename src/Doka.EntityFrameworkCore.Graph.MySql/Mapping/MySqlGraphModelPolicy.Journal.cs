namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphModelPolicy
{
    /// <inheritdoc />
    public void ConfigureJournal(
        IMutableModel model,
        GraphModelDescriptor descriptor,
        bool requireMariaDb
    )
    {
        var mariaDb = _current?.Context.Database.IsMariaDb();

        if (requireMariaDb && mariaDb is not true)
        {
            throw Unsupported("The graph change journal requires a configured MariaDB server.");
        }

        if (mariaDb is null)
        {
            return;
        }

        MySqlGraphJournalDefinition mapping;

        try
        {
            mapping = CreateJournal(descriptor, mySql: !mariaDb.Value);
        }
        catch (GraphMappingException failure) when (!requireMariaDb
            && failure.Reason is GraphMappingFailureReason.NativeFacetUnsupported)
        {
            // WHY: Only an unqualified layout can select exact comparison. Ownership conflicts,
            // invalid metadata and migration errors must still surface before the first write.
            return;
        }

        if (model.FindAnnotation(MySqlGraphJournalDefinition.AnnotationName) is not null)
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.SchemaConflict,
                "Only one graph can own the change journal in a database.");
        }

        model.SetAnnotation(MySqlGraphJournalDefinition.OwnerAnnotation, descriptor.Identity);
        model.SetAnnotation(MySqlGraphJournalDefinition.AnnotationName, mapping.Serialize());
    }

    private MySqlGraphJournalDefinition CreateJournal(
        GraphModelDescriptor descriptor,
        bool mySql
    )
    {
        if (!MySqlGraphJournalDefinition.Supports(descriptor)
            || (descriptor.GraphKeyType != typeof(int)
                && descriptor.GraphKeyType != typeof(long)
                && descriptor.GraphKeyType != typeof(string))
            || descriptor.Sources.FirstOrDefault(s => s.Kind is GraphSourceKind.Instance) is not { } instance
            || descriptor.Sources.FirstOrDefault(s => s.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
                is not { } node
            || descriptor.Sources.FirstOrDefault(s => s.Kind is GraphSourceKind.Edge) is not { EdgeKind: null } edge)
        {
            throw Unsupported("The journal requires a simple directed graph with self-edges and an instance table.");
        }

        RequirePrimary(instance, instance.GraphKey);
        RequirePrimary(node, node.GraphKey, node.Key);
        RequirePrimary(edge, edge.GraphKey, edge.SourceKey, edge.TargetKey);

        return new MySqlGraphJournalDefinition(
            Table(instance),
            Column(instance.GraphKey),
            Table(node),
            Column(node.GraphKey),
            Column(node.Key),
            Table(edge),
            Column(edge.GraphKey),
            Column(edge.SourceKey),
            Column(edge.TargetKey),
            legacy: false,
            mySql: mySql);
    }

    private static void RequirePrimary(
        GraphSourceDescriptor source,
        params GraphKeyDescriptor?[] coordinates
    )
    {
        if (source.Metadata.FindPrimaryKey() is not { } primary
            || !coordinates
                .Select(key => key?.Properties is [var property]
                    ? property.Metadata
                    : null)
                .SequenceEqual(primary.Properties))
        {
            throw Unsupported("Journal primary keys must follow the scoped graph coordinates in declaration order.");
        }
    }

    private string Column(
        GraphKeyDescriptor? key
    ) => MySqlGraphJournalDefinition.Column(key, _typeMappings)
        ?? throw Unsupported("The journal requires direct, single-column coordinates without converters.");

    private static string Table(
        GraphSourceDescriptor source
    )
    {
        var entity = source.Metadata;

        if (entity.GetTableName() is not { } table
            || entity.GetSchema() is not null
            || entity.IsOwned()
            || entity.BaseType is not null
            || entity
                .GetDerivedTypes()
                .Any()
            || entity.GetDeclaredQueryFilters()
                .Count
            != 0
            || entity.GetViewName() is not null
            || entity.GetSqlQuery() is not null
            || entity.GetFunctionName() is not null
            || source.Roles.Any(role => role.Kind is GraphRoleKind.SourceFilter))
        {
            throw Unsupported("The journal requires independent, unfiltered tables in the current database.");
        }

        return table;
    }
}
