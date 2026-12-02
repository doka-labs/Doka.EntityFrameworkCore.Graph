namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies a graph definition whose access is bound to a host context rental.</summary>
/// <remarks>
/// Obtain access through <c>context.Graph&lt;TAccess&gt;()</c>. The host owns and disposes the context.
/// Access objects follow EF's rule against overlapping operations on the same context.
/// </remarks>
[PublicAPI]
public abstract class GraphAccess
{
    private GraphBinding? _binding;

    /// <summary>Gets the existing context binding and rejects directly constructed, unbound access.</summary>
    private protected GraphBinding Binding => _binding
        ?? throw new InvalidOperationException("Obtain graph access from the host context's Graph<TAccess>() method.");

    /// <summary>Binds a newly constructed access object once, after its typed model has been qualified.</summary>
    internal void Bind(
        GraphBinding binding
    )
    {
        if (_binding is not null)
        {
            throw new InvalidOperationException("Graph access is already bound to a context.");
        }

        binding.Validate();
        ValidateBinding(binding);
        _binding = binding;
    }

    /// <summary>Checks that the immutable descriptor belongs to this exact access definition.</summary>
    private protected virtual void ValidateBinding(
        GraphBinding binding
    )
    {
        if (binding.Descriptor.AccessType != GetType())
        {
            throw new GraphMappingException("The graph descriptor belongs to another access definition.");
        }
    }
}
