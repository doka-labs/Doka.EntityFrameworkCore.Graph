namespace Doka.Graph;

/// <summary>Identifies one independently configured graph execution budget.</summary>
[PublicAPI]
public enum GraphBudgetKind
{
    /// <summary>The elapsed execution budget, including open-consumer pauses.</summary>
    ElapsedTime,

    /// <summary>The cumulative number of concrete examined transitions.</summary>
    ExaminedTransitions,

    /// <summary>The simultaneously retained graph-owned logical search and helper records.</summary>
    RetainedSearchStates,
}
