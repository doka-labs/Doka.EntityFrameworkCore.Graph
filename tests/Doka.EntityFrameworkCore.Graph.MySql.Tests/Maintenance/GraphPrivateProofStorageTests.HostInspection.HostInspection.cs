namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateProofStorageTests
{
    /// <summary>Holds one arranged private-storage inspection and the native resources it reads through.</summary>
    private sealed class HostInspection
    {
        private readonly string _evidence;
        private readonly MySqlGraphMutationScope _frame;
        private readonly MySqlGraphPhysicalSource.Range _range;

        internal HostInspection(
            NativeDatabase database,
            NativeContext context,
            GraphBinding definition,
            GraphPrivateProofSchema.Binding binding,
            MySqlGraphMutationScope frame,
            MySqlGraphPhysicalSource.Range range,
            string? expectedCheck,
            HostCheckEnforcement? enforcement,
            string evidence
        )
        {
            Database = database;
            Context = context;
            Definition = definition;
            Binding = binding;
            _frame = frame;
            _range = range;
            ExpectedCheck = expectedCheck;
            Enforcement = enforcement;
            _evidence = evidence;
        }

        internal NativeDatabase Database { get; }

        internal NativeContext Context { get; }

        internal GraphBinding Definition { get; }

        internal GraphPrivateProofSchema.Binding Binding { get; }

        internal string? ExpectedCheck { get; }

        internal HostCheckEnforcement? Enforcement { get; }

        /// <summary>Requires the installed private storage and completes the frame once it is admitted.</summary>
        internal async Task RequireAsync(
            CancellationToken cancellationToken
        )
        {
            var columns = await MySqlGraphPrivateProofStorage.RequireAsync(
                _frame,
                Definition,
                Binding,
                _range,
                cancellationToken);

            columns.Dispose();
            await _frame.CompleteAsync(cancellationToken);
        }

        internal string Evidence(
            Exception? failure
        ) => _evidence + Environment.NewLine + failure;
    }
}
