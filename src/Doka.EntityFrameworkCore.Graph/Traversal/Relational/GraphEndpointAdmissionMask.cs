namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Decodes the two independent endpoint flags transported by one qualified native scalar.</summary>
internal static class GraphEndpointAdmissionMask
{
    /// <summary>Reads source admission after validating the complete native mask domain.</summary>
    internal static bool Source(
        int mask
    )
    {
        Validate(mask);

        return (mask & 1) != 0;
    }

    /// <summary>Reads target admission after validating the complete native mask domain.</summary>
    internal static bool Target(
        int mask
    )
    {
        Validate(mask);

        return (mask & 2) != 0;
    }

    private static void Validate(
        int mask
    )
    {
        if ((uint)mask > 3)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "A native endpoint-admission scalar is outside its two-flag domain.");
        }
    }
}
