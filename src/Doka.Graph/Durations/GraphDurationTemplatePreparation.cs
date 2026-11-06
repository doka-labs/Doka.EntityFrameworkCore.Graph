namespace Doka.Graph;

/// <summary>Interprets raw fields once without confusing definition data with executable-domain validity.</summary>
internal static class GraphDurationTemplatePreparation
{
    /// <summary>Normalizes true boundaries and rate data while preserving signed raw constants.</summary>
    internal static GraphDurationFunction Interpret(
        GraphDurationSection section,
        GraphTimePolicy policy,
        out GraphTimeWindow window
    )
    {
        if (section is null)
        {
            throw new GraphDurationException(GraphDurationFailureReason.InvalidSection);
        }

        window = policy.NormalizeWindow(section.Window);

        return section switch
        {
            GraphDurationSection.Constant constant => GraphDurationArithmetic.RawConstant(constant.Duration),
            GraphDurationSection.Affine affine => GraphDurationArithmetic.Affine(
                affine.BaseDuration,
                policy.NormalizeStored(affine.OriginUtc),
                affine.ChangeTicks,
                affine.ElapsedTicks),
            _ => throw new GraphDurationException(GraphDurationFailureReason.InvalidSection),
        };
    }
}

/// <summary>Owns normalized raw declaration meaning without an operational DateTime clipping step.</summary>
internal readonly record struct GraphRawDurationSection(
    GraphTimeWindow Window,
    GraphDurationFunction Function
);
