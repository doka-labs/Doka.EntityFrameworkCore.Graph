namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateInstanceProofSchemaTests
{
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FamilyNode
    {
        public long Id { get; set; }
        public byte Kind { get; set; }
        public byte Flavor { get; set; }
        public long GraphId { get; set; }
    }

    public readonly record struct RangeKey<T>(
        byte Kind,
        T Id
    )
        where T : notnull;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RangeGraph<T> : GraphAccess<RangeKey<T>, long>
        where T : notnull;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RangeA<T>
        where T : notnull
    {
        public T Id { get; set; } = default!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RangeB<T>
        where T : notnull
    {
        public T Id { get; set; } = default!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RangeNode<T>
        where T : notnull
    {
        public long Id { get; set; }
        public byte Kind { get; set; }
        public T GraphId { get; set; } = default!;
    }
}
