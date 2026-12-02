namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises real observed populations, scoped native counts and revoked borrowed dependencies.</summary>
public sealed partial class GraphObservedRelationTests
{
    private static readonly string[] s_expectedStringNativeAlphaNativeAlpha = ["native:ALPHA", "native:alpha"];
    private readonly ITestOutputHelper _output;
    private readonly GraphDatabaseFixture _servers;

    public GraphObservedRelationTests(
        GraphDatabaseFixture servers,
        ITestOutputHelper output
    )
    {
        _servers = servers;
        _output = output;
    }

    /// <summary>Pairs each server with ordinary, excluded, empty and repeated-canonical populations.</summary>
    public static TheoryData<string, string, bool> Cases
    {
        get
        {
            var result = new TheoryData<string, string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var scenario in new[]
                    {
                        "ordinary",
                        "graph-filtered",
                        "host-filtered",
                        "empty",
                        "aliases",
                    })
                {
                    result.Add(target.Alias, scenario, false);
                    result.Add(target.Alias, scenario, true);
                }
            }

            return result;
        }
    }

    /// <summary>Uses a converted canonical node domain independently of its binary physical identity.</summary>
    public sealed class ObservedCodecGraph : GraphAccess<long, NativeCode>;

    /// <summary>Retains two binary physical rows in one native CI canonical equivalence class.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ObservedCodecNode : INativeHostEntity
    {
        /// <summary>Records any forbidden Host construction.</summary>
        public ObservedCodecNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the binary physical primary coordinate.</summary>
        public string Physical { get; set; } = string.Empty;

        /// <summary>Gets or sets the converted native CI canonical coordinate.</summary>
        public NativeCode Canonical { get; set; }

        /// <summary>Gets or sets the first exact native FK target.</summary>
        public int AltA { get; set; }

        /// <summary>Gets or sets the second exact native FK target.</summary>
        public int AltB { get; set; }
    }

    /// <summary>Supplies one genuine source owner without constructing a Host payload during reads.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ObservedCodecEdge : INativeHostEntity
    {
        /// <summary>Records any forbidden Host construction.</summary>
        public ObservedCodecEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical owner coordinate.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the shared original FK field.</summary>
        public int Endpoint { get; set; }

        /// <summary>Gets or sets the source navigation.</summary>
        public ObservedCodecNode From { get; set; } = null!;

        /// <summary>Gets or sets the target navigation.</summary>
        public ObservedCodecNode To { get; set; } = null!;
    }
}
