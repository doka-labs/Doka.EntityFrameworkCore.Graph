namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Chooses navigation relative to a position in the effective presentation order.</summary>
[PublicAPI]
public enum SeekDirection
{
    /// <summary>Selects entries after the position, or starts at the beginning.</summary>
    Forward,

    /// <summary>Selects entries before the position, or starts at the end.</summary>
    Backward,
}

/// <summary>Declares an explicit page size, boundary and optional exact pre-boundary total.</summary>
[PublicAPI]
public abstract record GraphPageRequest
{
    private protected GraphPageRequest() { }

    /// <summary>Gets the maximum number of returned entries.</summary>
    public abstract int Take { get; }

    /// <summary>Gets whether the exact total before the page boundary is requested.</summary>
    public abstract bool IncludeCount { get; }

    internal void Validate()
    {
        if (Take < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(Take));
        }

        if (this is Offset { Skip: < 0 })
        {
            throw new ArgumentOutOfRangeException(nameof(Offset.Skip));
        }

        if (this is Seek seek
            && !Enum.IsDefined(seek.Direction))
        {
            throw new ArgumentOutOfRangeException(nameof(Seek.Direction));
        }
    }

    /// <summary>Selects a page after a nonnegative number of entries.</summary>
    /// <param name="Skip">Number of entries to skip in the effective order.</param>
    /// <param name="Take">Maximum number of returned entries, including zero.</param>
    /// <param name="IncludeCount">Whether the exact pre-boundary total is requested.</param>
    [PublicAPI]
    public sealed record Offset(
        long Skip,
        int Take,
        bool IncludeCount = false
    ) : GraphPageRequest
    {
        /// <inheritdoc />
        public override int Take { get; } = Take;

        /// <inheritdoc />
        public override bool IncludeCount { get; } = IncludeCount;
    }

    /// <summary>Selects a page relative to stored order values without looking up an anchor row.</summary>
    /// <param name="Position">Boundary values, or null to begin at the chosen end.</param>
    /// <param name="Direction">Direction of navigation in the effective order.</param>
    /// <param name="Take">Maximum number of returned entries, including zero.</param>
    /// <param name="IncludeCount">Whether the exact pre-boundary total is requested.</param>
    [PublicAPI]
    public sealed record Seek(
        GraphPagePosition? Position,
        SeekDirection Direction,
        int Take,
        bool IncludeCount = false
    ) : GraphPageRequest
    {
        /// <inheritdoc />
        public override int Take { get; } = Take;

        /// <inheritdoc />
        public override bool IncludeCount { get; } = IncludeCount;
    }
}
