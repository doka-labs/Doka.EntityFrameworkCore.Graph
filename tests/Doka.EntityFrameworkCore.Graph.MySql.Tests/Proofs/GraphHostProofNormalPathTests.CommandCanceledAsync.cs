namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofNormalPathTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommandCanceledAsync_OriginalAsyncFaultTaskAndEveryArgument_AreForwardedExactly(
        bool canceled
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var original = new ProbeOriginal(new ConstructionProbe()) { FaultTask = completion.Task };
        IServiceCollection registrations = new ServiceCollection();
        registrations.AddScoped<IRelationalCommandDiagnosticsLogger>(_ => original);
        new MySqlGraphHostProofRegistration().ApplyServices(registrations);
        await using var provider = registrations.BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true });

        using var scope = provider.CreateScope();
        var wrapper = scope.ServiceProvider.GetRequiredService<IRelationalCommandDiagnosticsLogger>();
        await using var context = new NativeContext(OfflineGraphOptions());
        var connection = context.GetService<IRelationalConnection>();
        await using var command = connection.DbConnection.CreateCommand();
        var commandId = Guid.NewGuid();
        var connectionId = Guid.NewGuid();
        var failure = new InvalidOperationException("Native callback failure.");
        var started = DateTimeOffset.UtcNow;
        var duration = TimeSpan.FromTicks(17);
        Task? returned = null;
        bool completedEarly;

        // Act
        try
        {
            returned = canceled
                ? wrapper.CommandCanceledAsync(
                    connection,
                    command,
                    "DO 1",
                    context,
                    DbCommandMethod.ExecuteNonQuery,
                    commandId,
                    connectionId,
                    started,
                    duration,
                    CommandSource.ExecuteSqlRaw,
                    cancellationToken)
                : wrapper.CommandErrorAsync(
                    connection,
                    command,
                    "DO 1",
                    context,
                    DbCommandMethod.ExecuteNonQuery,
                    commandId,
                    connectionId,
                    failure,
                    started,
                    duration,
                    CommandSource.ExecuteSqlRaw,
                    cancellationToken);

            completedEarly = returned.IsCompleted;
            completion.SetResult();
            await returned.WaitAsync(cancellationToken);
        }
        finally
        {
            completion.TrySetResult();

            if (returned is not null)
            {
                _ = await Record.ExceptionAsync(() => returned.WaitAsync(cancellationToken));
            }
        }

        // Assert
        Assert.Same(completion.Task, returned);
        Assert.False(completedEarly);
        Assert.Equal(
            [
                connection,
                command,
                "DO 1",
                context,
                DbCommandMethod.ExecuteNonQuery,
                commandId,
                connectionId,
                canceled
                    ? null
                    : failure,
                started,
                duration,
                CommandSource.ExecuteSqlRaw,
                cancellationToken,
            ],
            original.FaultArguments);

        Assert.Null(MySqlGraphSessionLease.PeekAuthority(connection.DbConnection));
    }

    private static DbContextOptions<NativeContext> OfflineGraphOptions()
    {
        var options = new DbContextOptionsBuilder<NativeContext>();
        options.UseMySql(
            "Server=127.0.0.1;Database=Offline;UserID=offline;",
            MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
            native => native.UseGraphs());

        return options.Options;
    }
}
