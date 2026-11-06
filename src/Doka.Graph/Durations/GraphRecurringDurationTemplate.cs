namespace Doka.Graph;

/// <summary>Owns raw true domains and prototype functions before recurrence translation and masking.</summary>
internal sealed class GraphRecurringDurationTemplate
{
    private readonly GraphRawDurationSection[] _sections;

    private GraphRecurringDurationTemplate(
        GraphRawDurationSection[] sections,
        long templateAnchorTicks
    )
    {
        _sections = sections;
        TemplateAnchorTicks = templateAnchorTicks;
    }

    /// <summary>Gets the finite interpreted UTC prototype anchor used by calendar elapsed-phase binding.</summary>
    internal long TemplateAnchorTicks { get; }

    /// <summary>Borrows owned raw declaration meaning synchronously without exposing a writable buffer.</summary>
    internal ReadOnlySpan<GraphRawDurationSection> Sections => _sections;

    /// <summary>Copies and interprets declarations without deleting empty operational prototypes.</summary>
    internal static GraphRecurringDurationTemplate Create(
        ReadOnlySpan<GraphDurationSection> sections,
        DateTime templateAnchorUtc,
        GraphTimePolicy? policy = null
    )
    {
        var effective = policy ?? GraphTimePolicy.Ticks;
        var anchor = effective.NormalizeStored(templateAnchorUtc)
            .Ticks;

        var owned = new GraphRawDurationSection[sections.Length];

        for (var index = 0; index < sections.Length; index++)
        {
            var function = GraphDurationTemplatePreparation.Interpret(sections[index], effective, out var window);
            owned[index] = new GraphRawDurationSection(window, function);
        }

        return new GraphRecurringDurationTemplate(owned, anchor);
    }
}
