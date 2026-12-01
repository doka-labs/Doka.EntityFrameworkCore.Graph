namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes logical scalar cells using the actual finalized native projection ordinals.</summary>
internal sealed record GraphRelationalInputProjectionLayout(
    int[] Ordinals,
    string[] StoreTypes
)
{
    /// <summary>Gets whether off-page native projections can be evaluated without extra domain failures.</summary>
    internal bool TotalNativeProjection { get; init; }

    /// <summary>Gets whether native scalar values have a proved stable evaluation shape.</summary>
    internal bool StableNativeValues { get; init; }

    /// <summary>Gets whether the translated native evaluation has a proved repeatable scalar shape.</summary>
    internal bool RepeatableNativeEvaluation { get; init; }

    /// <summary>Gets actual finalized SQL aliases for exact native result-basis copying.</summary>
    internal string[] PhysicalAliases { get; init; } = [];

    /// <summary>Gets actual SQL scalar mappings, including typed getters and value converters.</summary>
    internal RelationalTypeMapping[] Mappings { get; init; } = [];

    /// <summary>Gets whether the original native SELECT already matches the complete logical transport.</summary>
    internal bool IsIdentity
    {
        get
        {
            if (Ordinals.Length != StoreTypes.Length)
            {
                return false;
            }

            // WHY: Compare each stored ordinal with its position and stop at the first nonidentity mapping.
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var index = 0; index < Ordinals.Length; index++)
            {
                if (Ordinals[index] != index)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
