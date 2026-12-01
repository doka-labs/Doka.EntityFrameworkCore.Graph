namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeInstalledStageOracleTests
{
    // WHY: Releasing it runs database I/O (dropping the restricted account), which this code performs only through
    // asynchronous APIs; a synchronous Dispose could only block on that I/O.
    private sealed class RestrictedAccount
        : IAsyncDisposable
    {
        private readonly string _account;
        private readonly MySqlConnection _administrator;

        private RestrictedAccount(
            MySqlConnection administrator,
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
            await using var command = _administrator.CreateCommand();
            command.CommandText = $$"""DROP USER {{_account}}""";
            await command.ExecuteNonQueryAsync(CancellationToken.None);
        }

        internal static async Task<RestrictedAccount> CreateAsync(
            MySqlConnection administrator,
            string database,
            CancellationToken cancellationToken
        )
        {
            var name = GraphFixtureIdentifier.AccountName("stage_probe");
            var password = Guid
                .NewGuid()
                .ToString("N");

            var account = $$"""'{{name}}'@'%'""";
            await using var command = administrator.CreateCommand();
            command.CommandText = $$"""CREATE USER {{account}} IDENTIFIED BY @password""";
            command.Parameters.Add(new MySqlParameter("@password", password));
            await command.ExecuteNonQueryAsync(cancellationToken);
            try
            {
                command.Parameters.Clear();
                command.CommandText = $$"""
                    GRANT SELECT (`Id`,`Value`) ON `{{database}}`.`OriginalSource` TO {{account}}
                    """;

                await command.ExecuteNonQueryAsync(cancellationToken);
                foreach (var table in new[] { "ObservedOwner", "ObservedStage" })
                {
                    command.CommandText = $$"""
                        GRANT SELECT,INSERT,DELETE ON `{{database}}`.`{{table}}` TO {{account}}
                        """;

                    await command.ExecuteNonQueryAsync(cancellationToken);
                }

                var transport = new MySqlConnectionStringBuilder(administrator.ConnectionString)
                {
                    UserID = name,
                    Password = password,
                    Pooling = false,
                };

                return new RestrictedAccount(administrator, account, transport.ConnectionString);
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
