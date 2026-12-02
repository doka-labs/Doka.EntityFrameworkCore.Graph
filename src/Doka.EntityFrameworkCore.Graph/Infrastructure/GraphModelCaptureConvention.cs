namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Captures physical facts after native budgeting and before runtime metadata is stripped.</summary>
internal sealed class GraphModelCaptureConvention : IModelFinalizingConvention
{
    private readonly IReadOnlyList<IGraphProviderModelPolicy> _policies;
    private readonly ITypeMappingSource _typeMappingSource;

    internal GraphModelCaptureConvention(
        IEnumerable<IGraphProviderModelPolicy> policies,
        ITypeMappingSource typeMappingSource
    )
    {
        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        _policies = Array.AsReadOnly(policies.ToArray());
        _typeMappingSource = typeMappingSource;
    }

    public void ProcessModelFinalizing(
        IConventionModelBuilder modelBuilder,
        IConventionContext<IConventionModelBuilder> context
    )
    {
        var model = modelBuilder.Metadata;
        var descriptors = GraphModelCompiler.Capture(model, _policies, _typeMappingSource);

        if (descriptors.Count == 0)
        {
            return;
        }

        var mutable = (IMutableModel)model;
        var manifest = GraphManifestCodeGenerator.Generate(descriptors);
        mutable.SetAnnotation(GraphManifest.AnnotationName, manifest);
        mutable.RemoveAnnotation(GraphDeclarationStore.AnnotationName);
        var source = (IModel)model;
        var fingerprint = GraphManifest.Fingerprint(source, descriptors);
        var nativeFingerprints = descriptors
            .SelectMany(descriptor => _policies.Select(policy =>
                new GraphPendingProviderFingerprint(policy, descriptor, policy.Fingerprint(descriptor))))
            .ToArray();

        // WHY: EF forbids runtime annotations on a mutable model. A finalized convention
        // installs the bridge after read-only validation and before native runtime copying.
        GraphModelMapping.Stage(
            source,
            new GraphPendingModelBindings(
                source,
                descriptors,
                fingerprint,
                manifest,
                Array.AsReadOnly(nativeFingerprints)));
    }
}
