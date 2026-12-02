namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeTemporaryDomainAlternativeTests
{
    // WHY: Releasing it runs database I/O (dropping the temporary account), which this code performs only through
    // asynchronous APIs; a synchronous Dispose could only block on that I/O.
    private sealed class TemporaryAccount
        : IAsyncDisposable
    {
        private readonly string _account;
        private readonly DbContext _administrator;

        private TemporaryAccount(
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

        public async ValueTask DisposeAsync()
        {
            await using var command = _administrator
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.CommandText = $$"""DROP USER {{_account}}""";
            await command.ExecuteNonQueryAsync(CancellationToken.None);
        }

        internal static async Task<TemporaryAccount> CreateAsync(
            DbContext administrator,
            string database,
            CancellationToken cancellationToken
        )
        {
            var name = GraphFixtureIdentifier.AccountName("stage");
            var password = Guid
                .NewGuid()
                .ToString("N");

            var mapping = administrator
                    .GetService<IRelationalTypeMappingSource>()
                    .FindMapping(typeof(string))
                ?? throw new InvalidOperationException("The native temporary fixture has no text mapping.");

            var account = $$"""{{mapping.GenerateSqlLiteral(name)}}@'%'""";
            await using var command = administrator
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.CommandText = $$"""CREATE USER {{account}} IDENTIFIED BY @password""";
            var input = command.CreateParameter();
            input.ParameterName = "@password";
            input.DbType = DbType.String;
            input.Value = password;
            command.Parameters.Add(input);
            await command.ExecuteNonQueryAsync(cancellationToken);

            try
            {
                command.Parameters.Clear();
                command.CommandText = $$"""
                    GRANT CREATE TEMPORARY TABLES ON {{administrator
                        .GetService<ISqlGenerationHelper>()
                        .DelimitIdentifier(database)}}.* TO {{account}}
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

                return new TemporaryAccount(administrator, account, transport.ConnectionString);
            }
            catch (Exception primary)
            {
                command.Parameters.Clear();
                command.CommandText = $$"""DROP USER {{account}}""";
                var cleanup = await Record.ExceptionAsync(async () =>
                    await command.ExecuteNonQueryAsync(CancellationToken.None));

                if (cleanup is not null)
                {
                    throw new AggregateException(primary, cleanup);
                }

                throw;
            }
        }
    }
}
