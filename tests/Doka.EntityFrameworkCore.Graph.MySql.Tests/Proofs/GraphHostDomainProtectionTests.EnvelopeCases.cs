namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostDomainProtectionTests
{
    /// <summary>Provides exact envelope rejection cases on every selected native profile.</summary>
    public static TheoryData<string, string> EnvelopeCases
    {
        get
        {
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var cases = new[]
            {
                "widen",
                "replacement",
                "foreign-context",
                "after-effect",
                "caller-mutation",
            };

            var result = new TheoryData<string, string>();

            foreach (var targetValue in targets)
            {
                foreach (var caseValue in cases)
                {
                    result.Add(targetValue.Alias, caseValue);
                }
            }

            return result;
        }
    }

    /// <summary>Lists every existing selected private-component composition without inventing initialization.</summary>
    public static TheoryData<string, string> PrivateOwnerCases
    {
        get
        {
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var modes = new[]
            {
                "mixed",
                "mixed-reverse",
                "mixed-global",
                "mixed-global-reverse",
                "private",
                "private-split",
                "global",
                "fixed",
            };

            var result = new TheoryData<string, string>();

            foreach (var targetValue in targets)
            {
                foreach (var modeValue in modes)
                {
                    result.Add(targetValue.Alias, modeValue);
                }
            }

            return result;
        }
    }

    /// <summary>Compares all-mapped domain coordinates with an explicitly selected literal source branch.</summary>
    public static TheoryData<string, bool> CompositeCases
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

    /// <summary>Changes real consumed facets while retaining the existing named native index shape.</summary>
    public static TheoryData<string, string> FacetDriftCases
    {
        get
        {
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var changes = new[]
            {
                "owner-sign",
                "owner-width",
                "dependency-width",
                "dependency-null",
                "missing",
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

    /// <summary>Provides inherited and explicit Host snapshot profiles without changing Graph defaults.</summary>
    public static TheoryData<string, string> SnapshotCases
    {
        get
        {
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var profiles = new[] { "inherited-stale", "on-stale", "off-stale", "on-unchanged" };
            var result = new TheoryData<string, string>();

            foreach (var targetValue in targets)
            {
                foreach (var profileValue in profiles)
                {
                    result.Add(targetValue.Alias, profileValue);
                }
            }

            return result;
        }
    }

    /// <summary>Separates real cleanup-only failures from supplied-token cancellation after native dispatch.</summary>
    public static TheoryData<string, bool> CatalogFaultCases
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

    /// <summary>Exercises bounded participation subsets and adversarial later-subset failures.</summary>
    public static TheoryData<string, string> ParticipationChunkCases
    {
        get
        {
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var modes = new[] { "none", "later-fault", "anchor-change" };
            var result = new TheoryData<string, string>();

            foreach (var targetValue in targets)
            {
                foreach (var modeValue in modes)
                {
                    result.Add(targetValue.Alias, modeValue);
                }
            }

            return result;
        }
    }

    /// <summary>Exercises the actual catalog, current-owner and dependency-range reader owners.</summary>
    public static TheoryData<string, string> ReaderStageCases
    {
        get
        {
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var stages = new[] { "catalog", "owner", "range" };
            var result = new TheoryData<string, string>();

            foreach (var targetValue in targets)
            {
                foreach (var stageValue in stages)
                {
                    result.Add(targetValue.Alias, stageValue);
                }
            }

            return result;
        }
    }

    /// <summary>Uses real native execution before independently faulting each owned resource.</summary>
    public static TheoryData<string, string> FinalProbeFaultCases
    {
        get
        {
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var stages = new[] { "read-reader-command", "reader-command", "command" };
            var result = new TheoryData<string, string>();

            foreach (var targetValue in targets)
            {
                foreach (var stageValue in stages)
                {
                    result.Add(targetValue.Alias, stageValue);
                }
            }

            return result;
        }
    }

    /// <summary>Contrasts real pre-marker InnoDB participation with no prior table read.</summary>
    public static TheoryData<string, bool> RollbackParticipantCases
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

    /// <summary>Exercises both actual native parsers under their original session or mutation cleanup owner.</summary>
    public static TheoryData<string, string, bool, bool> RuntimeReaderCases
    {
        get
        {
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var stages = new[] { "facts", "engine" };
            var result = new TheoryData<string, string, bool, bool>();

            foreach (var targetValue in targets)
            {
                foreach (var stageValue in stages)
                {
                    result.Add(targetValue.Alias, stageValue, false, false);
                    result.Add(targetValue.Alias, stageValue, false, true);
                    result.Add(targetValue.Alias, stageValue, true, false);
                    result.Add(targetValue.Alias, stageValue, true, true);
                }
            }

            return result;
        }
    }

    /// <summary>Exercises captured ordinary headers with finite, canceled and multi-subset membership reads.</summary>
    public static TheoryData<string, string> CapturedParticipationCases
    {
        get
        {
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var modes = new[] { "ordinary", "anchor-change", "cancel", "large" };
            var result = new TheoryData<string, string>();

            foreach (var targetValue in targets)
            {
                foreach (var modeValue in modes)
                {
                    result.Add(targetValue.Alias, modeValue);
                }
            }

            return result;
        }
    }

    /// <summary>Rejects another protection, another source definition, and ended result ownership.</summary>
    public static TheoryData<string, string> ParticipationOwnershipCases
    {
        get
        {
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var modes = new[] { "foreign-witness", "foreign-source", "released" };
            var result = new TheoryData<string, string>();

            foreach (var targetValue in targets)
            {
                foreach (var modeValue in modes)
                {
                    result.Add(targetValue.Alias, modeValue);
                }
            }

            return result;
        }
    }

    private static async Task SeedParticipationAsync(
        NativeDatabase database,
        bool large,
        CancellationToken cancellationToken
    )
    {
        await using var context = database.CreateContext();
        await using var connection = new MySqlConnection(
            context.Database.GetDbConnection()
                .ConnectionString);

        await connection.OpenAsync(cancellationToken);

        if (!large)
        {
            await ExecuteAsync(
                connection,
                "INSERT INTO `HostProofRules` (`Id`,`DomainId`,`NodeId`,`Enabled`) VALUES (101,7,11,1),(201,8,21,1)",
                cancellationToken);

            return;
        }

        var nodes = new StringBuilder("INSERT INTO `HostProofNodes` (`Id`,`DomainId`) VALUES ");
        var rules = new StringBuilder("INSERT INTO `HostProofRules` (`Id`,`DomainId`,`NodeId`,`Enabled`) VALUES ");

        for (var index = 0; index < 70; index++)
        {
            if (index != 0)
            {
                nodes.Append(',');
                rules.Append(',');
            }

            var node = (1000 + index).ToString(CultureInfo.InvariantCulture);
            nodes
                .Append('(')
                .Append(node)
                .Append(",7)");

            rules
                .Append('(')
                .Append((2000 + index).ToString(CultureInfo.InvariantCulture))
                .Append(",7,")
                .Append(node)
                .Append(',')
                .Append(
                    index % 2 == 0
                        ? '1'
                        : '0')
                .Append(')');
        }

        await ExecuteAsync(connection, nodes.ToString(), cancellationToken);
        await ExecuteAsync(connection, rules.ToString(), cancellationToken);
    }
}
