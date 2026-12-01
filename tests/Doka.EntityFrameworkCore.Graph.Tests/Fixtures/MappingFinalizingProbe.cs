namespace Doka.EntityFrameworkCore.Graph.Tests;

internal sealed class MappingFinalizingProbe
    : IModelFinalizingConvention
{
    private readonly Action<IConventionModel> _inspect;

    internal MappingFinalizingProbe(
        Action<IConventionModel> inspect
    )
    {
        _inspect = inspect;
    }

    public void ProcessModelFinalizing(
        IConventionModelBuilder modelBuilder,
        IConventionContext<
            IConventionModelBuilder> context
    ) => _inspect(modelBuilder.Metadata);
}
