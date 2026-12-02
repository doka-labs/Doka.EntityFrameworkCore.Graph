namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofPreparerProtocolTests
{
    private static void ConfigureOrdinary(
        ModelBuilder model
    )
    {
        model
            .Entity<OrdinaryRow>()
            .ToTable("OrdinaryRows")
            .HasKey(row => row.Id);

        model
            .Entity<OrdinaryRow>()
            .Property(row => row.Id)
            .ValueGeneratedNever();
    }

    private static (IList<IUpdateEntry> Entries, IUpdateAdapter Adapter, IUpdateEntry Entry) AddOrdinary(
        HostProofTestFixture fixture
    )
    {
        fixture.Context.Add(new OrdinaryRow { Id = 11 });
        var adapter = fixture
            .Context
            .GetService<IUpdateAdapterFactory>()
            .Create();

        var entry = adapter.Entries.Single(item => item.EntityType.ClrType == typeof(OrdinaryRow));

        return (new List<IUpdateEntry> { entry }, adapter, entry);
    }

    private static IEnumerable<ModificationCommandBatch> Expanded(
        IList<IUpdateEntry> entries,
        IUpdateEntry addition
    )
    {
        entries.Add(addition);

        yield break;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class OrdinaryRow
    {
        public long Id { get; set; }
    }

    private sealed class EntryBatch : ModificationCommandBatch
    {
        public EntryBatch(
            IReadOnlyList<IReadOnlyModificationCommand> commands
        )
        {
            ModificationCommands = commands;
        }

        public override IReadOnlyList<IReadOnlyModificationCommand> ModificationCommands { get; }

        public override bool RequiresTransaction => true;
        public override bool AreMoreBatchesExpected => false;

        public override bool TryAddCommand(
            IReadOnlyModificationCommand modificationCommand
        ) => throw new NotSupportedException();

        public override void Complete(
            bool moreBatchesExpected
        ) => throw new NotSupportedException();

        public override void Execute(
            IRelationalConnection connection
        ) => throw new NotSupportedException();

        public override Task ExecuteAsync(
            IRelationalConnection connection,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();
    }

    private sealed class EntryCommand : IReadOnlyModificationCommand
    {
        public EntryCommand(
            IReadOnlyList<IUpdateEntry> entries
        )
        {
            Entries = entries;
        }

        internal int ColumnReads { get; private set; }
        public ITable? Table => null;
        public IStoreStoredProcedure? StoreStoredProcedure => null;
        public string TableName => "Nodes";
        public string? Schema => null;

        public IReadOnlyList<IColumnModification> ColumnModifications
        {
            get
            {
                ColumnReads++;

                throw new InvalidOperationException("Lazy SQL column state must remain untouched.");
            }
        }

        public IReadOnlyList<IUpdateEntry> Entries { get; }

        public EntityState EntityState => EntityState.Added;
        public IColumnBase? RowsAffectedColumn => null;

        public void PropagateResults(
            RelationalDataReader relationalReader
        ) => throw new NotSupportedException();

        public void PropagateOutputParameters(
            DbParameterCollection parameterCollection,
            int baseParameterIndex
        ) => throw new NotSupportedException();
    }
}
