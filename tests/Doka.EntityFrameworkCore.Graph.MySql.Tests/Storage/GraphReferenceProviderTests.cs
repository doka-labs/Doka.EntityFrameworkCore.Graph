namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReferenceProviderTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphReferenceProviderTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Provides deliberately incompatible native facts to isolate selection validation.</summary>
    private class ForeignGraphReferenceProvider : GraphReferenceProvider
    {
        internal override string ProviderName => "foreign";

        internal override GraphStoreAddress CaptureAddress(
            DbContext context
        ) => throw new NotSupportedException();

        internal override GraphReferenceComparison<TGraphKey> GetGraphReferenceComparison<TGraphKey>(
            GraphModelDescriptor descriptor
        ) => throw new NotSupportedException();

        internal override void ValidateAddress(
            DbContext context,
            GraphStoreAddress captured
        ) => throw new NotSupportedException();

        internal override void ValidateExecutionAddress(
            GraphStoreAddress captured,
            DbConnection actualConnection,
            string? actualDatabase
        ) => throw new NotSupportedException();
    }

    // WHY: The test needs an open generic type to prove that it is rejected.
    // ReSharper disable UnusedTypeParameter
    private sealed class GenericReferenceProvider<T> : ForeignGraphReferenceProvider;

    // ReSharper restore UnusedTypeParameter

    /// <summary>Offers plausible display text without the native routing contract.</summary>
    private sealed class OpaqueReferenceConnection : DbConnection
    {
        [AllowNull]
        public override string ConnectionString
        {
            get => "Server=127.0.0.1;Database=GraphReferences;";
            set => throw new NotSupportedException();
        }

        public override string Database => "GraphReferences";
        public override string DataSource => "127.0.0.1";
        public override string ServerVersion => "12.3.3-MariaDB";
        public override ConnectionState State => ConnectionState.Closed;

        public override void ChangeDatabase(
            string databaseName
        ) => throw new NotSupportedException();

        public override void Close() { }

        public override void Open() => throw new InvalidOperationException("Opaque reference attempted IO.");

        protected override DbTransaction BeginDbTransaction(
            IsolationLevel isolationLevel
        ) => throw new NotSupportedException();

        protected override DbCommand CreateDbCommand() => throw new NotSupportedException();
    }
}
