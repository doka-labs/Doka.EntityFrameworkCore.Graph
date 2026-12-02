namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPairGuardConcurrencyTests
{
    /// <summary>Separates the native reference route and all four actually selected adjacency layouts.</summary>
    public static TheoryData<string, string> Layouts
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in s_layoutNames)
                {
                    cases.Add(target.Alias, layout);
                }
            }

            return cases;
        }
    }

    /// <summary>Distinguishes native alias self identity from an ordinary two-endpoint edge.</summary>
    public static TheoryData<string, string, bool> Identities
    {
        get
        {
            var cases = new TheoryData<string, string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in s_layoutNames)
                {
                    cases.Add(target.Alias, layout, false);
                    cases.Add(target.Alias, layout, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Separates simple/reversed pairs from independent multigraph owner identities.</summary>
    public static TheoryData<string, string, bool, bool> Absences
    {
        get
        {
            var cases = new TheoryData<string, string, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in s_layoutNames)
                {
                    foreach (var named in new[] { false, true })
                    {
                        cases.Add(target.Alias, layout, named, false);
                        cases.Add(target.Alias, layout, named, true);
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Separates inactive-retained document mismatch from incomplete retained coverage.</summary>
    public static TheoryData<string, string> InvalidRetained
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, "document");
                cases.Add(target.Alias, "coverage");
            }

            return cases;
        }
    }

    /// <summary>
    /// Separates failures before command dispatch from faults after an actual successful header INSERT.
    /// </summary>
    public static TheoryData<string, bool> Dispatches
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Separates direct literal coordinates from real principal-join family binding.</summary>
    public static TheoryData<string, bool> EndpointFamilies => BooleanModes;

    /// <summary>
    /// Runs both explicitly named boolean modes of each consuming native control on selected servers.
    /// </summary>
    public static TheoryData<string, bool> BooleanModes
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>
    /// Covers each real derived guard row, including both retained generations and pair orientations.
    /// </summary>
    public static TheoryData<string, string, bool, ulong, byte> DerivedGuards
    {
        get
        {
            var cases = new TheoryData<string, string, bool, ulong, byte>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in s_layoutNames.Where(layout => layout is not "none"))
                {
                    foreach (var generation in new[] { 1UL, 2UL })
                    {
                        cases.Add(target.Alias, layout, false, generation, 0);
                        cases.Add(target.Alias, layout, false, generation, 1);
                        cases.Add(target.Alias, layout, true, generation, 0);
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Separates the actual named and simple removal overloads in every selected physical layout.</summary>
    public static TheoryData<string, string, bool> PresentRemovals
    {
        get
        {
            var cases = new TheoryData<string, string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in s_layoutNames)
                {
                    cases.Add(target.Alias, layout, false);
                    cases.Add(target.Alias, layout, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Checks the absent self-pair address in each retained native layout generation.</summary>
    public static TheoryData<string, string, ulong> AbsentPairGenerations
    {
        get
        {
            var cases = new TheoryData<string, string, ulong>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in s_layoutNames.Where(layout => layout is not "none"))
                {
                    cases.Add(target.Alias, layout, 1UL);
                    cases.Add(target.Alias, layout, 2UL);
                }
            }

            return cases;
        }
    }

    /// <summary>Isolates owner gaps from physical-original FK waits through real compact-original parents.</summary>
    public static TheoryData<string, string, ulong> AbsentOwnerGenerations
    {
        get
        {
            var cases = new TheoryData<string, string, ulong>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in new[] { "originals", "both" })
                {
                    cases.Add(target.Alias, layout, 1UL);
                    cases.Add(target.Alias, layout, 2UL);
                }
            }

            return cases;
        }
    }

    /// <summary>Separates the four adjacency layouts from the deliberately coarser native reference barrier.</summary>
    public static TheoryData<string, string> AdjacencyLayouts
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in s_layoutNames.Where(layout => layout is not "none"))
                {
                    cases.Add(target.Alias, layout);
                }
            }

            return cases;
        }
    }
}
