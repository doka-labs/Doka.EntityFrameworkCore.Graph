namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Makes accidental payload evaluation observable without a host entity or native source.</summary>
public sealed class MutationProbeValues
{
    public int Reads { get; private set; }

    // WHY: The type mirrors the nullable Note column this value is mapped to.
    // ReSharper disable once ReturnTypeCanBeNotNullable
    public string? Note
    {
        get
        {
            Reads++;
            throw new InvalidOperationException("Common preparation must not evaluate the payload.");
        }
    }
}
