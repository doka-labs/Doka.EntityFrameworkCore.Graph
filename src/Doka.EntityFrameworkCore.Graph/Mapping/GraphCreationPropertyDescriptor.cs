namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Preserves generation/default obligations without supplying an implicit replacement value.</summary>
internal sealed record GraphCreationPropertyDescriptor(
    GraphPropertyDescriptor Property,
    GraphCreationValueSource ValueSource,
    GraphNativeCreationFacts NativeCreation
)
{
    /// <summary>Allows omission when SQL nullability or an actual server producer supplies the destination.</summary>
    internal bool CanOmitForNativeInsert => Property.IsNullable
        || NativeCreation is { HasServerDefault: true } or { IsComputed: true } or { IsServerIdentity: true };

    /// <summary>Allows supplied values only under the retained insertion contract.</summary>
    internal bool CanAssignForNativeInsert => NativeCreation is
        { BeforeSaveBehavior: PropertySaveBehavior.Save, IsComputed: false, RejectsSuppliedIdentity: false };

    /// <summary>Requires retained native storage for generated destinations or restricted insertion behavior.</summary>
    internal bool RequiresCapturedNativeStorage
        => NativeCreation is { HasServerDefault: true } or { IsComputed: true } or { IsServerIdentity: true }
            || Property.ValueGenerated is not ValueGenerated.Never
            || NativeCreation is { BeforeSaveBehavior: not PropertySaveBehavior.Save };
}
