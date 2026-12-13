namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphModelPolicy
{
    public string Fingerprint(
        GraphModelDescriptor descriptor
    )
    {
        var model = descriptor.Sources.Count == 0
            ? throw Unsupported("A native model fingerprint requires the captured source model.")
            : descriptor.Sources[0].Metadata.Model;

        var selected = GraphModelFactSelection.SelectedProperties(descriptor);
        var entities = GraphModelFingerprint.Entities(descriptor, model, selected);
        var facts = CaptureEntities(
            entities,
            selected,
            descriptor.NativeFacts?.TimePrecision ?? GraphTimePrecision.Microseconds,
            descriptor.NativeFacts?.FixedInstanceKey,
            ProjectionFacts(
                descriptor
                    .Sources
                    .SelectMany(source => source
                        .Roles
                        .Where(role => role is { Kind: GraphRoleKind.EntityProjection, NavigationName: not null })
                        .Select(role => role.NavigationName is { } name
                            ? source.Metadata.FindNavigation(name)
                            : null))
                    .OfType<IConventionNavigation>()),
            descriptor
                .Workset
                .InstalledObservedEntities
                .Concat(descriptor.Workset.InstalledResultEntities)
                .SelectMany(entity => entity.GetProperties())
                .ToHashSet<IReadOnlyProperty>(ReferenceEqualityComparer.Instance));

        var builder = new StringBuilder();

        // WHY: A later convention must not redirect journal DDL or enroll a different graph.
        if (model.FindAnnotation(MySqlGraphJournalDefinition.AnnotationName)
                ?.Value is string journal)
        {
            GraphModelFingerprint.Add(builder, journal);
            GraphModelFingerprint.Add(
                builder,
                model.FindAnnotation(MySqlGraphJournalDefinition.OwnerAnnotation)
                    ?.Value as string);
        }

        AppendProperties(builder, model, facts, selected.ToHashSet());
        GraphModelFingerprint.AppendIndexes(builder, facts);
        GraphModelFingerprint.Add(
            builder,
            facts.RequiresAccessPathQualification.ToString(CultureInfo.InvariantCulture));

        GraphModelFingerprint.AppendChecks(builder, entities);

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }

    private void AppendProperties(
        StringBuilder builder,
        IReadOnlyModel model,
        GraphProviderModelFacts facts,
        HashSet<IReadOnlyProperty> selectedSet
    )
    {
        foreach (var property in facts
            .Properties
            .OrderBy(property => property.EntityName, StringComparer.Ordinal)
            .ThenBy(property => property.PropertyName, StringComparer.Ordinal)
            .ThenBy(property => property.Schema, StringComparer.Ordinal)
            .ThenBy(property => property.TableName, StringComparer.Ordinal))
        {
            GraphModelFingerprint.Add(builder, property.EntityName);
            GraphModelFingerprint.Add(builder, property.PropertyName);
            GraphModelFingerprint.Add(builder, property.Schema);
            GraphModelFingerprint.Add(builder, property.TableName);
            GraphModelFingerprint.Add(builder, property.ColumnName);
            GraphModelFingerprint.Add(builder, property.ColumnType);
            GraphModelFingerprint.Add(builder, property.Collation);
            GraphModelFingerprint.Add(builder, property.CharacterSet?.AnnotationName);
            GraphModelFingerprint.Add(builder, property.CharacterSet?.Value);
            GraphModelFingerprint.Add(builder, property.ProviderClrType?.AssemblyQualifiedName);
            GraphModelFingerprint.Add(builder, property.IsNullable.ToString(CultureInfo.InvariantCulture));
            GraphModelFingerprint.Add(builder, property.MaxLength?.ToString(CultureInfo.InvariantCulture));
            GraphModelFingerprint.Add(builder, property.Precision?.ToString(CultureInfo.InvariantCulture));
            GraphModelFingerprint.Add(builder, property.Scale?.ToString(CultureInfo.InvariantCulture));
            GraphModelFingerprint.Add(builder, property.Unicode?.ToString(CultureInfo.InvariantCulture));
            GraphModelFingerprint.Add(builder, property.ExpectedStagingDefaultSql);
            var metadata = model
                    .FindEntityType(property.EntityName)
                    ?.FindProperty(property.PropertyName)
                ?? throw Unsupported("A consumed native graph property was removed after capture.");

            var mapping = Mapping((IConventionProperty)metadata);
            GraphModelFingerprint.Add(
                builder,
                selectedSet.Contains(metadata)
                    ? mapping.Converter?.ConvertToProviderExpression.ToString()
                    : null);

            GraphModelFingerprint.Add(
                builder,
                selectedSet.Contains(metadata)
                    ? mapping.Converter?.ConvertFromProviderExpression.ToString()
                    : null);
        }
    }
}
