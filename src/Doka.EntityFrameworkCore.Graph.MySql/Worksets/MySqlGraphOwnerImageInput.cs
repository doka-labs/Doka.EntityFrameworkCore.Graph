namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Owns a once-bound opaque comparison input without asserting native row participation.</summary>
internal sealed class MySqlGraphOwnerImageInput : IDisposable
{
    private readonly GraphKeyDescriptor _key;
    private readonly RelationalTypeMapping _mapping;
    private MySqlGraphNativeParameter? _input;

    private MySqlGraphOwnerImageInput(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphSourceDescriptor source,
        GraphRoleDescriptor ownerRole,
        GraphKeyDescriptor key,
        IProperty property,
        RelationalTypeMapping mapping,
        MySqlGraphNativeParameter input
    )
    {
        Frame = frame;
        Binding = binding;
        Source = source;
        OwnerRole = ownerRole;
        Property = property;
        _key = key;
        _mapping = mapping;
        _input = input;
    }

    private MySqlGraphMutationScope Frame { get; }
    private GraphBinding Binding { get; }
    internal GraphSourceDescriptor Source { get; }
    internal GraphRoleDescriptor OwnerRole { get; }
    internal IProperty Property { get; }

    /// <summary>Releases only this input snapshot; no namespace, row or source ownership was acquired.</summary>
    public void Dispose()
    {
        if (_input is null)
        {
            return;
        }

        _input = null;
        Frame.Execution.Release(2);
    }

    /// <summary>Binds only the declared whole-key field through its actual mapping once.</summary>
    internal static MySqlGraphOwnerImageInput Bind(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphSourceDescriptor source,
        GraphRoleDescriptor ownerRole,
        GraphSourceKey canonicalOwner,
        CancellationToken cancellationToken
    )
    {
        frame.Validate(cancellationToken);
        RequireBinding(frame, binding);
        var key = RequireRole(binding, source, ownerRole);
        var property = key.Components[0].Property!.Metadata;

        if (!key.CanonicalType.IsInstanceOfType(canonicalOwner.UntypedValue))
        {
            throw Invalid("The opaque owner input differs from its exact canonical key type.");
        }

        frame.Execution.Retain(2);

        try
        {
            var mapping = property.GetRelationalTypeMapping();
            using var command = frame.Lease.NativeConnection.CreateCommand();
            var bound = MySqlGraphCommand.BindNativeParameter(
                command,
                new MySqlGraphParameter("ownerImage", mapping, canonicalOwner.UntypedValue, property.IsNullable));

            if (bound is not MySqlParameter { Direction: ParameterDirection.Input } native
                || !MySqlGraphNativeParameter.Supports(native.Value))
            {
                throw Invalid("The opaque encoder did not bind a supported actual native input parameter.");
            }

            var captured = MySqlGraphNativeParameter.CaptureNative(native);
            var input = new MySqlGraphOwnerImageInput(
                frame,
                binding,
                source,
                ownerRole,
                key,
                property,
                mapping,
                captured);

            input.RequireCurrent(frame, binding, source, ownerRole);

            return input;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(MySqlGraphMutationCleanup.Release(frame.Boundary, frame.Execution, 2, primary));

            throw;
        }
    }

    /// <summary>Checks the same frame, captured binding and exact declared scalar owner occurrence.</summary>
    internal void RequireCurrent(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphSourceDescriptor source,
        GraphRoleDescriptor ownerRole
    )
    {
        ObjectDisposedException.ThrowIf(_input is null, this);

        if (!ReferenceEquals(frame, Frame)
            || !ReferenceEquals(binding, Binding)
            || !ReferenceEquals(source, Source)
            || !ReferenceEquals(ownerRole, OwnerRole))
        {
            throw Invalid("The opaque comparison input belongs to another actual frame or owner occurrence.");
        }

        frame.Validate(CancellationToken.None);
        RequireBinding(frame, binding);
        var key = RequireRole(binding, source, ownerRole);

        if (!ReferenceEquals(key, _key)
            || !ReferenceEquals(key.Components[0].Property!.Metadata, Property)
            || !ReferenceEquals(Property.GetRelationalTypeMapping(), _mapping))
        {
            throw Invalid("The opaque comparison input lost its actual key, field or mapping.");
        }
    }

    /// <summary>Clones the original value and all native facets without invoking a comparer or encoder.</summary>
    internal MySqlParameter CreateParameter(
        string name
    )
    {
        RequireCurrent(Frame, Binding, Source, OwnerRole);
        var input = _input ?? throw new ObjectDisposedException(nameof(MySqlGraphOwnerImageInput));
        var parameter = input.CreateNativeParameter();
        parameter.ParameterName = $$"""@{{name}}""";

        return parameter;
    }

    /// <summary>Supplies only the original initialized-input recipe to the existing native command binder.</summary>
    internal MySqlGraphParameter Parameter(
        string name
    )
    {
        RequireCurrent(Frame, Binding, Source, OwnerRole);

        var input = _input ?? throw new ObjectDisposedException(nameof(MySqlGraphOwnerImageInput));

        return new MySqlGraphParameter(name, _mapping, input.RetainInputValue(), Property.IsNullable);
    }

    private static GraphKeyDescriptor RequireRole(
        GraphBinding binding,
        GraphSourceDescriptor source,
        GraphRoleDescriptor role
    )
    {
        if (binding.Descriptor.Sources.All(candidate => !ReferenceEquals(candidate, source))
            || !GraphSourceScope.IsAuxiliary(source.Kind)
            || !ReferenceEquals(GraphSourceScope.OwnerRole(source), role)
            || !GraphSourceScope.RequiresOwnerImage(binding.Descriptor, source)
            || role.KeyBinding is not { Components.Count: 1 } key
            || !key.CanonicalType.IsGenericType
            || key.CanonicalType.GetGenericTypeDefinition() != typeof(SimpleEdgeKey<>)
            || key.Components[0] is not { Path.Count: 0, Property: { } property }
            || source
                .Metadata
                .GetProperties()
                .All(candidate => !ReferenceEquals(candidate, property.Metadata)))
        {
            throw Invalid("The opaque input requires its exact declared scalar simple-edge owner binding.");
        }

        return key;
    }

    private static void RequireBinding(
        MySqlGraphMutationScope frame,
        GraphBinding binding
    )
    {
        if (!ReferenceEquals(binding, frame.Binding))
        {
            frame.RequireHostBinding(binding);
        }

        if (!ReferenceEquals(binding.Context, frame.Lease.Context))
        {
            throw Invalid("The opaque input belongs to another actual native context.");
        }
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
