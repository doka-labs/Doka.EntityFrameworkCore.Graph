namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphPagePositionTests
{
    private static (LambdaExpression First, LambdaExpression Second) BindingShapes(
        string shape
    ) => shape switch
    {
        "assignment" => (value => new BindingDto { A = value },
            (Expression<Func<long, BindingDto>>)(value => new BindingDto { B = value })),
        "list" => ((Expression<Func<long, BindingDto>>)(value => new BindingDto { Left = { value } }),
            (Expression<Func<long, BindingDto>>)(value => new BindingDto { Right = { value } })),
        "nested" => ((Expression<Func<long, BindingDto>>)(value => new BindingDto { First = { A = value } }),
            (Expression<Func<long, BindingDto>>)(value => new BindingDto { Second = { A = value } })),
        _ => throw new ArgumentOutOfRangeException(nameof(shape)),
    };

    private sealed class BindingDto
    {
        public BindingHost First { get; } = new();

        public BindingHost Second { get; } = new();

        // WHY: The tests build member bindings to these members and inspect the expressions, not the values.
        // ReSharper disable once UnusedAutoPropertyAccessor.Local
        public long A { get; init; }

        // WHY: The tests build member bindings to B and inspect the expressions, not the value.
        // ReSharper disable once UnusedAutoPropertyAccessor.Local
        public long B { get; init; }

        // WHY: The tests build member bindings to Left and inspect the expressions, not the contents.
        // ReSharper disable once CollectionNeverQueried.Local
        public List<long> Left { get; } = [];

        // WHY: The tests build member bindings to Right and inspect the expressions, not the contents.
        // ReSharper disable once CollectionNeverQueried.Local
        public List<long> Right { get; } = [];
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class BindingHost
    {
        public long Id { get; set; }
        public long A { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FixedBindingGraph : GraphAccess<int, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class FixedBindingEdge
    {
        public long From { get; set; }
        public long To { get; set; }
    }

    private sealed class OpaqueInput
    {
        internal int GetterReads { get; private set; }

        // WHY: The test asserts that Graph never reads this getter.
        // ReSharper disable once UnusedMember.Local
        public int Value
        {
            get
            {
                GetterReads++;

                throw new InvalidOperationException("An opaque binding getter must never execute.");
            }
        }
    }

    private sealed class ThrowingSequence : IEnumerable<long>
    {
        internal int Moves { get; private set; }

        public IEnumerator<long> GetEnumerator()
        {
            Moves++;
            throw new InvalidOperationException("A deferred binding sequence must never execute.");
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private static class StaticInput
    {
        internal static long Limit;
        internal static readonly object Unsupported = new();
    }
}
