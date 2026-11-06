namespace Doka.Graph;

/// <summary>Selects internal set candidates without changing the public graph contract.</summary>
internal sealed partial record GraphAlgorithmOptions
{
    /// <summary>Chooses pair-preserving production or a qualified shared reverse existence search.</summary>
    internal GraphExistentialStrategy ExistentialStrategy { get; init; }

    /// <summary>Chooses direct final-query evaluation or a qualified operation-local composed basis.</summary>
    internal GraphResultBasisStrategy ResultBasisStrategy { get; init; }
}

/// <summary>Identifies independently retained exact existential execution paths.</summary>
internal enum GraphExistentialStrategy
{
    PairRelation,
    CommonReverse,
}

/// <summary>Identifies independently retained exact final result evaluation paths.</summary>
internal enum GraphResultBasisStrategy
{
    Direct,
    Shared,
    SharedIndexed,
}
