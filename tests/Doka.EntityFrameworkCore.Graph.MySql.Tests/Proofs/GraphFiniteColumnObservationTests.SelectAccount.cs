namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphFiniteColumnObservationTests
{
    // WHY: Releasing it runs database I/O (dropping the restricted account), which this code performs only through
    // asynchronous APIs; a synchronous Dispose could only block on that I/O.
    /// <summary>Owns one generated test account and only its grants within this isolated database.</summary>
    private sealed class SelectAccount
        : IAsyncDisposable
    {
        private readonly string _account;
        private readonly DbContext _administrator;

        private SelectAccount(
            DbContext administrator,
            string account,
            string connectionString
        )
        {
            _administrator = administrator;
            _account = account;
            ConnectionString = connectionString;
        }

        internal string ConnectionString { get; }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            await using var command = _administrator
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.CommandText = $$"""DROP USER {{_account}}""";
            await command.ExecuteNonQueryAsync(CancellationToken.None);
        }

        internal static async Task<SelectAccount> CreateAsync(
            FiniteFixture owned,
            bool columnOnly,
            CancellationToken cancellationToken
        )
        {
            var administrator = owned.Context;
            var name = GraphFixtureIdentifier.AccountName("meta");
            var password = Guid
                .NewGuid()
                .ToString("N");

            var text = administrator
                    .GetService<IRelationalTypeMappingSource>()
                    .FindMapping(typeof(string))
                ?? throw new InvalidOperationException("The actual provider text literal mapping is absent.");

            var account = $$"""{{text.GenerateSqlLiteral(name)}}@'%'""";
            await using var command = administrator
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.CommandText = $$"""CREATE USER {{account}} IDENTIFIED BY @password""";
            var secret = command.CreateParameter();
            secret.ParameterName = "@password";
            secret.DbType = DbType.String;
            secret.Value = password;
            command.Parameters.Add(secret);
            await command.ExecuteNonQueryAsync(cancellationToken);

            try
            {
                command.Parameters.Clear();
                var sql = administrator.GetService<ISqlGenerationHelper>();
                command.CommandText = $$"""
                    {{(columnOnly ? "GRANT SELECT (`Id`) ON " : "GRANT SELECT ON ")}}{{
                        sql.DelimitIdentifier("NativeGraphs", owned.Database.Name)
                    }} TO {{account}}
                    """;

                await command.ExecuteNonQueryAsync(cancellationToken);
                var transport = new MySqlConnectionStringBuilder(
                    administrator.Database.GetDbConnection()
                        .ConnectionString)
                {
                    UserID = name,
                    Password = password,
                    Pooling = false,
                };

                return new SelectAccount(administrator, account, transport.ConnectionString);
            }
            catch (Exception failure)
            {
                command.Parameters.Clear();
                command.CommandText = $$"""DROP USER {{account}}""";
                var cleanup = await Record.ExceptionAsync(async () =>
                    await command.ExecuteNonQueryAsync(CancellationToken.None));

                if (cleanup is not null)
                {
                    throw new AggregateException(failure, cleanup);
                }

                throw;
            }
        }
    }
}
