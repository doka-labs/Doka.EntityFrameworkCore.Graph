namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Controls validation coverage and the retained issue sample.</summary>
[PublicAPI]
public sealed record GraphValidationOptions
{
    /// <summary>Gets the configured areas to inspect.</summary>
    public GraphValidationAreas Areas { get; init; } = GraphValidationAreas.AllConfigured;

    /// <summary>Gets the maximum retained individual findings; omitted findings remain counted.</summary>
    /// <remarks>This display cap does not stop inspection or replace the Host's execution budgets.</remarks>
    public int MaximumFindings { get; init; } = 128;

    internal void Validate()
    {
        if (Areas == 0
            || (Areas & ~GraphValidationAreas.AllConfigured) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(Areas));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(MaximumFindings);
    }
}
