namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    /// <summary>Combines real applicable corruption forms with the selected physical layouts.</summary>
    public static TheoryData<string, string, bool, string> Corruptions
    {
        get
        {
            var cases = new TheoryData<string, string, bool, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in new[] { "native", "nodes", "originals", "both" })
                {
                    foreach (var named in new[] { false, true })
                    {
                        foreach (var corruption in new[]
                            {
                                "missing-arc",
                                "coherent-directed",
                                "coherent-undirected",
                                "incomplete-coverage",
                                "missing-active",
                            })
                        {
                            cases.Add(target.Alias, layout, named, corruption);
                        }

                        if (layout is "nodes" or "both")
                        {
                            cases.Add(target.Alias, layout, named, "withdrawn-isolate");
                            cases.Add(target.Alias, layout, named, "zero-isolate");
                        }

                        if (layout is "originals" or "both")
                        {
                            cases.Add(target.Alias, layout, named, "missing-original-map");
                        }
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Uses every requested layout and both original identity forms.</summary>
    public static TheoryData<string, string, bool> Layouts => MaintenanceFixture.Layouts();

    /// <summary>Retains both forbidden metadata mutations as actual native constraint counterexamples.</summary>
    public static TheoryData<string, string, bool, bool> NativeMetadataConstraints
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
                foreach (var layout in new[] { "native", "nodes", "originals", "both" })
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

    /// <summary>Combines every layout with both native metadata publication transitions.</summary>
    public static TheoryData<string, string, bool, bool> MetadataPublications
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
                foreach (var layout in new[] { "native", "nodes", "originals", "both" })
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

    /// <summary>Selects each applicable actual local derived writer and removal role.</summary>
    public static TheoryData<string, string, bool, string> LocalDmlFaults
    {
        get
        {
            var cases = new TheoryData<string, string, bool, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in new[] { "native", "nodes", "originals", "both" })
                {
                    foreach (var named in new[] { false, true })
                    {
                        cases.Add(target.Alias, layout, named, "insert-arc");
                        cases.Add(target.Alias, layout, named, "delete-arc");

                        if (named)
                        {
                            cases.Add(target.Alias, layout, named, "delete-owner");
                        }

                        if (layout is "originals" or "both")
                        {
                            cases.Add(target.Alias, layout, named, "delete-map");
                        }
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Targets the productive physical drain and both metadata reader families.</summary>
    public static TheoryData<string, string, bool> ReaderFailures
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
                foreach (var stage in new[] { "drain", "header-unique", "header-row", "generations" })
                {
                    cases.Add(target.Alias, stage, false);
                    cases.Add(target.Alias, stage, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Exercises the two actual protected-node comparison producers.</summary>
    public static TheoryData<string, string, bool> EndpointReaderFailures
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
                foreach (var stage in new[] { "same-physical", "same-node" })
                {
                    cases.Add(target.Alias, stage, false);
                    cases.Add(target.Alias, stage, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Enumerates each selected native server exactly once.</summary>
    public static TheoryData<string> NativeTargets
    {
        get
        {
            var cases = new TheoryData<string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias);
            }

            return cases;
        }
    }

    /// <summary>Combines optional synthetic wrapper read faults with a real native owner cleanup failure.</summary>
    public static TheoryData<string, bool> LiteralReaderFailures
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

    /// <summary>Uses both installed prefix drift and a genuinely replaced physical primary locator.</summary>
    public static TheoryData<string, bool> NativeIndexAuthorities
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

    /// <summary>Exercises participating and fully filtered current populations under native primary drift.</summary>
    public static TheoryData<string, bool> CurrentPrimaryPopulations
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

    /// <summary>Combines a native case alias, a contradiction, and an actual missing point.</summary>
    public static TheoryData<string, string, long> RepeatedScopePoints
    {
        get
        {
            var cases = new TheoryData<string, string, long>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, "alpha", 1L);
                cases.Add(target.Alias, "BETA", 1L);
                cases.Add(target.Alias, "alpha", 99L);
            }

            return cases;
        }
    }

    /// <summary>Charges the real text-key facts independently of the immutable source-page budget.</summary>
    public static TheoryData<string, string, int> TextFactBudgetCases
    {
        get
        {
            var cases = new TheoryData<string, string, int>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, "standalone", 4);
                cases.Add(target.Alias, "protected", 8);
                cases.Add(target.Alias, "dependent", 14);
            }

            return cases;
        }
    }

    /// <summary>Pairs a transparent wrapper with one that conceals an actual forbidden self edge.</summary>
    public static TheoryData<string, bool> NativeStructureReaders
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

    /// <summary>Retains extra graph predicates on a complete physical primary-key point.</summary>
    public static TheoryData<string, string> PhysicalPointScopes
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
                foreach (var mode in new[] { "current", "foreign", "missing" })
                {
                    cases.Add(target.Alias, mode);
                }
            }

            return cases;
        }
    }

    /// <summary>Pairs a live point origin with the same genuine origin disposed before dependent reading.</summary>
    public static TheoryData<string, bool> SourceDependencyLifetimes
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
}
