namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks shared row composition without replacing backend codec or authority tests.</summary>
public sealed partial class GraphAdjacencyRowEncodingTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly string[] s_namesItem1 = ["Item1"];
    private static readonly string[] s_namesItem2 = ["Item2"];

    private sealed class Probe
    {
        public Probe(
            object?[] canonical,
            long first,
            long second
        )
        {
            Canonical = canonical;
            First = first;
            Second = second;
        }

        internal object?[] Canonical { get; }
        internal long First { get; }
        internal long Second { get; }
        internal int CanonicalReads { get; set; }
        internal int PrincipalReads { get; set; }
    }

    private readonly struct Values : IGraphAdjacencyEndpointValues
    {
        private readonly Columns _columns;
        private readonly Probe _probe;

        public Values(
            Columns columns,
            Probe probe
        )
        {
            _columns = columns;
            _probe = probe;
        }

        public IProperty Property(
            string name
        ) => _columns.P(name);

        // WHY: The member keeps the nullable signature of the contract it implements.
        // ReSharper disable once ReturnTypeCanBeNotNullable
        public IProperty? FindProperty(
            string name
        ) => _columns.P(name);

        // WHY: The member keeps the nullable signature of the contract it implements.
        // ReSharper disable once ReturnTypeCanBeNotNullable
        public IProperty? WitnessColumn(
            IProperty selected
        ) => selected;

        // WHY: The member keeps the nullable signature of the contract it implements.
        // ReSharper disable once ReturnTypeCanBeNotNullable
        public object? PrincipalValue(
            IProperty property,
            StoreObjectIdentifier table
        )
        {
            _probe.PrincipalReads++;

            return property.Name == "A"
                ? _probe.First
                : _probe.Second;
        }

        public object?[] CanonicalValues()
        {
            _probe.CanonicalReads++;

            return _probe.Canonical;
        }

        public GraphAdjacencyEndpointWitnessDescriptor Endpoint(
            GraphAdjacencyEndpointSide side
        ) => _columns.Endpoint(side);
    }
}
