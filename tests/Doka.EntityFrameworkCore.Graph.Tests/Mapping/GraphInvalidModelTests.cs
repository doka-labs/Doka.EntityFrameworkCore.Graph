namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphInvalidModelTests
{
    private static byte ReadKind(
        ResourceRow row
    ) => row.Kind;

    private sealed class CallbackFailure : Exception;

    private sealed record ResourceParts(
        byte Kind,
        long LocalId
    );

    /// <summary>Supplies two type-compatible public members differing only in ordinal casing.</summary>
    private sealed class CaseFoldAmbiguousParts
    {
        public CaseFoldAmbiguousParts(

            // WHY: The key component expression binds this constructor shape; Graph must never run it, so it throws
            // instead of reading its values.
            // ReSharper disable once UnusedParameter.Local
            Guid id
        )
        {
            throw new InvalidOperationException("The ambiguous component constructor must not execute.");
        }

        // WHY: This malformed declaration must be inspected without materializing the fixture.
        // ReSharper disable once UnassignedGetOnlyAutoProperty
        public Guid Id { get; }

        // WHY: Id and ID must coexist to exercise ordinal member ambiguity.
        // WHY: This malformed declaration must be inspected without materializing the fixture.
        // ReSharper disable once InconsistentNaming
        // ReSharper disable once UnassignedGetOnlyAutoProperty
        public Guid ID { get; }
    }

    private sealed class ThrowingParts
    {
        // WHY: The key component expression binds this constructor shape; Graph must never run it, so it
        // throws instead of reading its values.
        public ThrowingParts(

            // WHY: The key expression binds this constructor shape; Graph never runs it, so kind is never read.
            // ReSharper disable once UnusedParameter.Local
            byte kind,

            // WHY: The key expression binds this constructor shape; Graph never runs it, so localId is never read.
            // ReSharper disable once UnusedParameter.Local
            long localId
        )
        {
            throw new InvalidOperationException("Component constructor was executed during declaration.");
        }

        // WHY: This malformed declaration must be inspected without materializing the fixture.
        // ReSharper disable once UnassignedGetOnlyAutoProperty
        public byte Kind { get; }

        // WHY: This malformed declaration must be inspected without materializing the fixture.
        // ReSharper disable once UnassignedGetOnlyAutoProperty
        public long LocalId { get; }
    }

    private class BaseParts
    {
        // WHY: This malformed declaration must be inspected without materializing the fixture.
        // ReSharper disable once UnassignedGetOnlyAutoProperty
        public byte Kind { get; }
    }

    private sealed class AmbiguousParts : BaseParts
    {
        public new readonly byte Kind;

        public AmbiguousParts(
            byte kind,
            long localId
        )
        {
            Kind = kind;
            LocalId = localId;
        }

        public long LocalId { get; }
    }
}
