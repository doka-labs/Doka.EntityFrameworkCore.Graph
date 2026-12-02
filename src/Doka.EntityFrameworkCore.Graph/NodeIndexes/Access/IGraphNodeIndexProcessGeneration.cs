namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Represents one published process-local index generation independently of its index shape.</summary>
internal interface IGraphNodeIndexProcessGeneration
{
    /// <summary>Invalidates the generation so later reads cannot observe it.</summary>
    void Invalidate();
}
