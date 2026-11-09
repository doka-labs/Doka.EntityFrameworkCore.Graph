namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Binds feature owners through the native original-row and proof mechanisms.</summary>
internal static class MySqlGraphCanonicalIdentity
{
    // WHY: The shared policy invokes this native mechanism without constructing another closure or owner state.
    private static readonly Func<
        GraphModelDescriptor,
        GraphSourceDescriptor,
        Expression,
        GraphRelationalCanonicalIdentity.SimpleParts,
        Func<GraphSourceDescriptor, IQueryable>,
        Expression> s_simpleOwnerValue = MySqlGraphOriginalIdentity.FeatureOwnerValue;

    /// <summary>Matches a feature's complete mapped owner reference against the actual parent row.</summary>
    internal static Expression FeatureOwner(
        GraphModelDescriptor descriptor,
        GraphSourceDescriptor owner,
        Expression ownerRow,
        GraphRoleDescriptor ownerRole,
        Expression featureRow,
        Func<GraphSourceDescriptor, IQueryable> currentRoot
    ) => GraphRelationalCanonicalIdentity.FeatureOwnerCore(
        descriptor,
        owner,
        ownerRow,
        ownerRole,
        featureRow,
        key => MySqlGraphOriginalIdentity.FeatureOwner(descriptor, owner, ownerRow, key, featureRow, currentRoot));

    /// <summary>Matches the same owner tuple using actual observed canonical principal relations.</summary>
    internal static Expression FeatureOwnerObserved(
        GraphModelDescriptor descriptor,
        GraphSourceDescriptor owner,
        Expression ownerRow,
        GraphRoleDescriptor ownerRole,
        Expression featureRow,
        Func<GraphSourceDescriptor, GraphKeyDescriptor, MySqlGraphObservedRelation> observed
    ) => GraphRelationalCanonicalIdentity.FeatureOwnerCore(
        descriptor,
        owner,
        ownerRow,
        ownerRole,
        featureRow,
        key => MySqlGraphOriginalIdentity.FeatureOwnerObserved(
            descriptor,
            owner,
            ownerRow,
            key,
            featureRow,
            observed));

    /// <summary>Matches a typed projected owner value without decoding a converted key in SQL.</summary>
    internal static Expression FeatureOwnerValue(
        GraphModelDescriptor descriptor,
        GraphSourceDescriptor owner,
        Expression ownerRow,
        GraphRoleDescriptor ownerRole,
        object typedOwnerModel,
        Func<GraphSourceDescriptor, IQueryable> currentRoot
    ) => GraphRelationalCanonicalIdentity.FeatureOwnerValueCore(
        descriptor,
        owner,
        ownerRow,
        ownerRole,
        typedOwnerModel,
        currentRoot,
        s_simpleOwnerValue);
}
