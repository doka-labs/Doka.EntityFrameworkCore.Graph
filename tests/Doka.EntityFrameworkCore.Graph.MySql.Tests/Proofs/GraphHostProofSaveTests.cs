namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises the real explicit Host save before the first typed graph access.</summary>
public sealed partial class GraphHostProofSaveTests
{
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Initializes the service with the borrowed Host context.</summary>
    /// <param name="fixture">Owns isolated databases on the selected Testcontainers servers.</param>
    public GraphHostProofSaveTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Runs each Host component composition on every selected native server.</summary>
    public static TheoryData<string, bool> Compositions
    {
        get
        {
            var result = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias, false);
                result.Add(target.Alias, true);
            }

            return result;
        }
    }

    /// <summary>Runs the same native behavior on every selected patch profile.</summary>
    public static TheoryData<string> Targets
    {
        get
        {
            var result = new TheoryData<string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias);
            }

            return result;
        }
    }

    private sealed class AuxiliaryFailureObservation : DbCommandInterceptor
    {
        internal Exception? NativeFailure { get; private set; }

        /// <inheritdoc />
        public override Task CommandFailedAsync(
            DbCommand command,
            CommandErrorEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText.Contains("UPDATE `HostSaveSentinels`", StringComparison.OrdinalIgnoreCase))
            {
                NativeFailure = eventData.Exception;
            }

            return Task.CompletedTask;
        }
    }

    private sealed class HostVersionParameterMutation : DbCommandInterceptor
    {
        internal bool Armed { get; set; }
        internal int Mutations { get; private set; }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed && command.CommandText.Contains("UPDATE `HostSaveOwners`", StringComparison.OrdinalIgnoreCase))
            {
                for (var index = 0; index < command.Parameters.Count; index++)
                {
                    if (command.Parameters[index].Value is string value
                        && value.StartsWith(
                            "state-",
                            StringComparison.Ordinal))
                    {
                        command.Parameters[index].Value = "changed-native-parameter";
                        Mutations++;
                        Armed = false;
                        break;
                    }
                }
            }

            return ValueTask.FromResult(result);
        }
    }
}
