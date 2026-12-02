namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostReadProofCompiledModelTests
{
    private static Dictionary<string, string> Generate(
        MappingContext context,
        ServiceProvider services
    )
    {
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(MappingContext),
            ModelNamespace = "GraphAcceptance.HostReadCoverage",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        return services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(
                context.GetService<IDesignTimeModel>()
                    .Model,
                options)
            .ToDictionary(file => file.Path, file => file.Code);
    }

    private static IModel ReadModel(
        Assembly assembly
    )
    {
        var model = assembly
            .GetTypes()
            .Single(type => typeof(IModel).IsAssignableFrom(type)
                && type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

        return (IModel)model.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
    }

    private static int ReplaceBinaryConstant(
        JsonNode node,
        string before,
        string after
    )
    {
        if (node is not JsonArray array)
        {
            return 0;
        }

        if (array is [JsonValue type, _, _]
            && type.TryGetValue<string>(out var token)
            && token == GraphCompiledModelBindings.TypeToken(typeof(byte[]))
            && array[1] is JsonValue kind
            && kind.TryGetValue<string>(out var tag)
            && tag == "bytes"
            && array[2] is JsonValue value
            && value.TryGetValue<string>(out var content)
            && content == before)
        {
            array[2] = after;

            return 1;
        }

        var replaced = 0;

        // WHY: Traverse the JSON array by index while recursively replacing constants in its children.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < array.Count; index++)
        {
            if (array[index] is { } child)
            {
                replaced += ReplaceBinaryConstant(child, before, after);
            }
        }

        return replaced;
    }

    private static Type StandalonePrivateAccess(
        string mode
    ) => mode switch
    {
        "fixed" or "deep" => typeof(FixedGraph),
        "auxiliary" => typeof(FeatureGraph),
        _ => typeof(RetainedPrivateGraph),
    };

    private static Dictionary<string, string> RewritePrivateManifest(
        Dictionary<string, string> files,
        ServiceProvider services,
        string manifest,
        JsonNode root
    )
    {
        var helper = services.GetRequiredService<ICSharpHelper>();
        var original = helper.Literal(manifest);
        var changed = helper.Literal(root.ToJsonString());

        return files.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.Replace(original, changed, StringComparison.Ordinal));
    }

    private static Type AddressAccess(
        string mode
    ) => mode switch
    {
        "optional" or "required" => typeof(GraphAddressCarrierModelTests.OptionalGraph),
        "tph" => typeof(GraphAddressCarrierModelTests.TphGraph),
        "literal-codec" => typeof(GraphAddressCarrierModelTests.LiteralCodecGraph),
        "feature-scoped" or "feature-inherited" => typeof(FeatureGraph),
        _ => typeof(GraphAddressCarrierModelTests.AddressGraph),
    };

    private static void ConfigureAddressModel(
        ModelBuilder model,
        string mode
    )
    {
        if (mode is "optional" or "required")
        {
            GraphAddressCarrierModelTests.ConfigureOptional(model, optional: mode is "optional");
        }
        else if (mode is "tph")
        {
            GraphAddressCarrierModelTests.ConfigureTph(model);
        }
        else if (mode is "literal-codec")
        {
            GraphAddressCarrierModelTests.ConfigureLiteralCodec(model);
        }
        else if (mode is "feature-scoped" or "feature-inherited")
        {
            GraphFeatureOwnerIndexModel.Configure(model, scoped: mode is "feature-scoped");
        }
        else if (mode.StartsWith("legacy", StringComparison.Ordinal))
        {
            GraphAddressCarrierModelTests.ConfigureLegacy(model, completePk: mode is "legacy-full");
        }
        else
        {
            GraphAddressCarrierModelTests.ConfigureScalar(model);
        }
    }

    private static void DowngradePrivateManifest(
        JsonNode root,
        int version
    )
    {
        root[0] = version;

        var definitions = root[1]!.AsArray();

        // WHY: The parent JSON array stays structurally unchanged while legacy fields are removed from its children.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var definitionIndex = 0; definitionIndex < definitions.Count; definitionIndex++)
        {
            var definition = definitions[definitionIndex];

            definition!
                .AsArray()
                .RemoveAt(17);

            if (version is 3)
            {
                definition
                    .AsArray()
                    .RemoveAt(16);
            }

            var sources = definition[12]!.AsArray();

            // WHY: The parent JSON array stays structurally unchanged while legacy fields are removed from its
            // children.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < sources.Count; sourceIndex++)
            {
                var source = sources[sourceIndex];

                var creations = source![13]!.AsArray();

                // WHY: The parent JSON array stays structurally unchanged while legacy fields are removed from its
                // children.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var creationIndex = 0; creationIndex < creations.Count; creationIndex++)
                {
                    var creation = creations[creationIndex];

                    // WHY: Legacy profiles used the same trivial destination contract without
                    // the v5 native-creation fact slot; key tuples already use the existing v3 codec.
                    creation!
                        .AsArray()
                        .RemoveAt(2);
                }
            }
        }
    }
}
