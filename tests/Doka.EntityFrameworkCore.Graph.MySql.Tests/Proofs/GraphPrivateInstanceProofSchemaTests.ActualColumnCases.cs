namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateInstanceProofSchemaTests
{
    /// <summary>Retains distinct declared source and normalized private-family representations.</summary>
    public static TheoryData<string, string> ActualColumnCases
    {
        get
        {
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var changes = new[]
            {
                "none",
                "source-label",
                "source-case",
                "private-width",
                "private-collation",
                "valid-quote",
                "valid-space",
                "valid-attributes",
                "valid-doubledquote",
                "valid-trailing",
                "valid-set-order",
                "source-set-order",
            };

            var result = new TheoryData<string, string>();

            foreach (var targetValue in targets)
            {
                foreach (var changeValue in changes)
                {
                    result.Add(targetValue.Alias, changeValue);
                }
            }

            return result;
        }
    }

    /// <summary>Separates actual DDL escaping from a later change of the current native SQL mode.</summary>
    public static TheoryData<string, bool> CatalogModeCases
    {
        get
        {
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var result = new TheoryData<string, bool>();

            foreach (var targetValue in targets)
            {
                result.Add(targetValue.Alias, false);
                result.Add(targetValue.Alias, true);
            }

            return result;
        }
    }

    /// <summary>Separates member spelling from ordinal drift under both actual DDL escaping modes.</summary>
    public static TheoryData<string, bool, string> FiniteSourceDriftCases
    {
        get
        {
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var result = new TheoryData<string, bool, string>();

            foreach (var targetValue in targets)
            {
                result.Add(targetValue.Alias, false, "case");
                result.Add(targetValue.Alias, true, "case");
                result.Add(targetValue.Alias, false, "order");
                result.Add(targetValue.Alias, true, "order");
            }

            return result;
        }
    }

    public static TheoryData<string, string, byte, byte, int> DomainCases
    {
        get
        {
            var cases = new TheoryData<string, string, byte, byte, int>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, "branches", 0, 0, 0);
                cases.Add(target.Alias, "branches", 1, 0, 0);
                cases.Add(
                    target.Alias,
                    "branches",
                    2,
                    0,
                    target.IsMariaDb
                        ? 4025
                        : 3819);

                cases.Add(target.Alias, "correlated", 0, 1, 0);
                cases.Add(target.Alias, "correlated", 1, 0, 0);
                cases.Add(
                    target.Alias,
                    "correlated",
                    0,
                    0,
                    target.IsMariaDb
                        ? 4025
                        : 3819);

                cases.Add(
                    target.Alias,
                    "correlated",
                    1,
                    1,
                    target.IsMariaDb
                        ? 4025
                        : 3819);

                cases.Add(target.Alias, "allmapped", 2, 2, 0);
                cases.Add(target.Alias, "mixed", 0, 2, 0);
                cases.Add(target.Alias, "mixed", 2, 0, 0);
                cases.Add(
                    target.Alias,
                    "mixed",
                    1,
                    1,
                    target.IsMariaDb
                        ? 4025
                        : 3819);
            }

            return cases;
        }
    }

    public static TheoryData<string, byte, long, int> LocalCases
    {
        get
        {
            var cases = new TheoryData<string, byte, long, int>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, 0, 7, 0);
                cases.Add(
                    target.Alias,
                    1,
                    7,
                    target.IsMariaDb
                        ? 4025
                        : 3819);

                cases.Add(target.Alias, 0, 999, 1452);
            }

            return cases;
        }
    }

    public static TheoryData<string, string> RepresentationCases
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
                foreach (var representation in new[]
                    {
                        "varchar",
                        "char",
                        "binary",
                        "fixedbinary",
                        "decimal",
                        "unsigned",
                        "mixedsign",
                        "bit",
                        "time",
                    })
                {
                    cases.Add(target.Alias, representation);
                }
            }

            return cases;
        }
    }

    public static TheoryData<string, bool, bool> CharacterCases
    {
        get
        {
            var cases = new TheoryData<string, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false, false);
                cases.Add(target.Alias, true, false);
                cases.Add(target.Alias, false, true);
                cases.Add(target.Alias, true, true);
            }

            return cases;
        }
    }

    public static TheoryData<string, string> GuidCases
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
                foreach (var storeType in new[] { "char(36)", "varchar(36)", "binary(16)", "uuid" })
                {
                    cases.Add(target.Alias, storeType);
                }
            }

            return cases;
        }
    }

    public static TheoryData<string, bool> WorksetCases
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

    /// <summary>Combines selected engines with both prepared and unprepared GUID round-trip paths.</summary>
    public static TheoryData<string, bool> GuidWireCases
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

    public static TheoryData<string, string, string, string, string, string, string> FiniteDomainCases
    {
        get
        {
            var cases = new TheoryData<string, string, string, string, string, string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(
                    target.Alias,
                    "enum-overlap",
                    "enum('a','b')",
                    "enum('b','c')",
                    "enum('a','b','c')",
                    "b",
                    "b");

                cases.Add(
                    target.Alias,
                    "enum-reordered",
                    "enum('a','b')",
                    "enum('b','a')",
                    "enum('a','b')",
                    "a",
                    "a");

                cases.Add(
                    target.Alias,
                    "enum-alias",
                    "enum('a','b')",
                    "enum('A','c')",
                    "enum('a','b','c')",
                    "a",
                    "A");

                cases.Add(
                    target.Alias,
                    "set-overlap",
                    "set('a','b')",
                    "set('b','c')",
                    "set('a','b','c')",
                    "a,b",
                    "b,c");

                cases.Add(
                    target.Alias,
                    "set-reordered",
                    "set('a','b')",
                    "set('b','a')",
                    "set('a','b')",
                    "a,b",
                    "a,b");

                cases.Add(
                    target.Alias,
                    "set-reordered-single",
                    "set('a','b')",
                    "set('b','a')",
                    "set('a','b')",
                    "a",
                    "a");
            }

            return cases;
        }
    }

    /// <summary>
    /// Pairs MySQL targets with an ENUM label at the complete-key boundary, beyond MySQL's label limit.
    /// </summary>
    public static TheoryData<string, bool> OversizedFiniteLabelCases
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

                if (!target.IsMariaDb)
                {
                    cases.Add(target.Alias, false);
                    cases.Add(target.Alias, true);
                }
            }

            return cases;
        }
    }
}
