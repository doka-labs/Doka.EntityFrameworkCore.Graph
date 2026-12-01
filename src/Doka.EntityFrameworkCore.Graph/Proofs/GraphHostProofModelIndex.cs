namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Indexes finite selected proof footprints once per actual model, without write permission.</summary>
internal sealed partial class GraphHostProofModelIndex
{
    internal static readonly GraphHostProofModelIndex Empty = new([], []);
    private readonly IModel? _captureModel;
    private readonly Dictionary<IEntityType, GraphHostProofEntitySelection> _entities;
    private readonly GraphHostProofModelIndex? _modelIndex;

    private GraphHostProofModelIndex(
        IReadOnlyList<GraphModelDescriptor> definitions,
        Dictionary<IEntityType, GraphHostProofEntitySelection> entities,
        GraphHostProofModelIndex? modelIndex = null,
        IModel? captureModel = null
    )
    {
        Definitions = definitions;
        _entities = entities;
        _modelIndex = modelIndex;
        _captureModel = captureModel;
        Entities = Array.AsReadOnly(
            entities
                .Values
                .OrderBy(entity => entity.Metadata.Name, StringComparer.Ordinal)

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray());
    }

    /// <summary>Gets definitions selecting proof coordination or maintained adjacency.</summary>
    internal IReadOnlyList<GraphModelDescriptor> Definitions { get; }

    /// <summary>Gets the immutable finite entity footprint, including actual shared-column aliases.</summary>
    internal IReadOnlyList<GraphHostProofEntitySelection> Entities { get; }

    /// <summary>Gets whether forwarding a save requires no selected graph footprint.</summary>
    internal bool IsEmpty => Definitions.Count == 0;

    /// <summary>Finds an actual entry type without scanning graph definitions, host properties or the model.</summary>
    internal GraphHostProofEntitySelection? Find(
        IEntityType entityType
    ) => _entities.GetValueOrDefault(entityType);

    /// <summary>Extends this actual model's finite source admission only for requested direct capture.</summary>
    internal GraphHostProofModelIndex WithDirectCapture(
        GraphModelDescriptor definition
    ) => Create(
        Definitions
            .Append(definition)
            .Distinct()
            .ToArray(),
        definition,
        _modelIndex ?? this,
        _captureModel is not null);

    /// <summary>Adds feature owners only for an explicitly controlled save on this actual model.</summary>
    internal GraphHostProofModelIndex WithFeatureCapture(
        IReadOnlyList<GraphModelDescriptor> definitions
    ) => definitions.Any(definition => definition.Sources.Any(HasFeatures)
        || GraphNodeIndexImpact.HasSynchronous(definition))
        ? Create(definitions, null, this, true)
        : this;

    /// <summary>Requires the original model authority even when a requested capture adds source admission.</summary>
    internal bool BelongsTo(
        GraphHostProofModelIndex modelIndex,
        IModel model
    ) => ReferenceEquals(this, modelIndex)
        || (ReferenceEquals(_modelIndex, modelIndex) && ReferenceEquals(_captureModel, model));

    private static bool HasFeatures(
        GraphSourceDescriptor source
    ) => source.Roles.Any(role => role.Kind is
        GraphRoleKind.CostRead
        or GraphRoleKind.DurationConstant
        or GraphRoleKind.DurationRead
        or GraphRoleKind.MinimumTransfer
        or GraphRoleKind.MaximumWait
        or GraphRoleKind.JourneyAvailabilityRule
        or GraphRoleKind.ValidityStart
        or GraphRoleKind.ValidityEnd
        or GraphRoleKind.ValidityPresence
        or GraphRoleKind.RecurrenceRead
        or GraphRoleKind.DurationStart);
}
