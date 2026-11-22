namespace Doka.EntityFrameworkCore.Graph.Benchmarks.Tests;

/// <summary>Checks request ownership and resource configuration without needing a Docker daemon.</summary>
public sealed class GraphContainerPolicyTests
{
    /// <summary>Retains endpoint, API selection and session headers while removing the extra request clock.</summary>
    [Fact]
    public void Build_EndpointDelegation_PreservesAuthenticationAndSessionMetadata()
    {
        // Arrange
        var original = new DockerEndpointAuthenticationConfiguration(new Uri("http://127.0.0.1:1"));
        var session = Guid.NewGuid();
        var configured = new GraphDockerEndpointConfiguration(original);

        // Act
        using var client = configured
            .GetDockerClientBuilder(session)
            .Build();

        // Assert
        Assert.Equal(original.Endpoint, configured.Endpoint);
        Assert.Equal(original.Version, configured.Version);
        Assert.Same(original.AuthProvider, configured.AuthProvider);
        Assert.Equal(Timeout.InfiniteTimeSpan, client.Options.Timeout);
        Assert.Equal(session.ToString("D"), client.Options.Headers["x-tc-sid"]);
    }

    /// <summary>A request stalled after dispatch still obeys its caller's cancellation.</summary>
    [Fact]
    public async Task GetVersionAsync_UnlimitedDockerRequest_StillCancelsAfterTheServerReceivesIt()
    {
        // Arrange
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var address = (IPEndPoint)listener.LocalEndpoint;
        var original = new DockerEndpointAuthenticationConfiguration(
            new Uri("http://127.0.0.1:" + address.Port.ToString(CultureInfo.InvariantCulture)));

        var configured = new GraphDockerEndpointConfiguration(original);
        using var client = configured
            .GetDockerClientBuilder(Guid.NewGuid())
            .Build();

        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        // Act
        var pending = client.System.GetVersionAsync(cancellation.Token);
        var failure = await Record.ExceptionAsync(() => ObserveAndDrainAsync(
            listener,
            pending,
            cancellation,
            ReadHeadersAsync,
            TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(Timeout.InfiniteTimeSpan, client.Options.Timeout);
        Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
    }

    /// <summary>An interrupted header observer preserves its original failure and drains the request.</summary>
    [Fact]
    public async Task GetVersionAsync_FailedHeaderObservation_DrainsTheRequestAndPreservesItsPrimaryFailure()
    {
        // Arrange
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var address = (IPEndPoint)listener.LocalEndpoint;
        var configured = new GraphDockerEndpointConfiguration(
            new DockerEndpointAuthenticationConfiguration(
                new Uri("http://127.0.0.1:" + address.Port.ToString(CultureInfo.InvariantCulture))));

        using var client = configured
            .GetDockerClientBuilder(Guid.NewGuid())
            .Build();

        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var primary = new IOException("The request-header observation failed.");

        // Act
        var pending = client.System.GetVersionAsync(cancellation.Token);
        var failure = await Record.ExceptionAsync(() => ObserveAndDrainAsync(
            listener,
            pending,
            cancellation,
            async (reader, cancellationToken) =>
            {
                await reader.ReadLineAsync(cancellationToken);

                throw primary;
            },
            TestContext.Current.CancellationToken));

        // Assert
        Assert.Same(primary, failure);
        Assert.True(cancellation.IsCancellationRequested);
        Assert.True(pending.IsCompleted);
    }

    /// <summary>A canceled pending header read cannot strand the separately owned Docker request.</summary>
    [Fact]
    public async Task GetVersionAsync_CanceledHeaderRead_StillCancelsAndDrainsTheRequest()
    {
        // Arrange
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var address = (IPEndPoint)listener.LocalEndpoint;
        var configured = new GraphDockerEndpointConfiguration(
            new DockerEndpointAuthenticationConfiguration(
                new Uri("http://127.0.0.1:" + address.Port.ToString(CultureInfo.InvariantCulture))));

        using var client = configured
            .GetDockerClientBuilder(Guid.NewGuid())
            .Build();

        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var headerCancellation = new CancellationTokenSource();

        // Act
        var pending = client.System.GetVersionAsync(cancellation.Token);
        var failure = await Record.ExceptionAsync(() => ObserveAndDrainAsync(
            listener,
            pending,
            cancellation,
            async (reader, cancellationToken) =>
            {
                await reader.ReadLineAsync(cancellationToken);

                // WHY: ObserveAndDrainAsync awaits this observer before either cancellation source leaves its using
                // scope.
                // ReSharper disable once AccessToDisposedClosure
                var incomplete = reader.ReadToEndAsync(headerCancellation.Token);

                // WHY: ObserveAndDrainAsync awaits this observer before either cancellation source leaves its using
                // scope.
                // ReSharper disable once AccessToDisposedClosure
                // WHY: Inject cancellation inline at this controlled callback phase before the boundary or pending
                // read resumes.
                // ReSharper disable once MethodHasAsyncOverload
                headerCancellation.Cancel();
                await incomplete;
            },
            TestContext.Current.CancellationToken));

        // Assert
        Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        Assert.True(headerCancellation.IsCancellationRequested);
        Assert.True(cancellation.IsCancellationRequested);
        Assert.True(pending.IsCompleted);
    }

    /// <summary>Resource bounds preserve existing networking instead of replacing the Host configuration.</summary>
    [Fact]
    public void ConfigureMemory_MemoryBounds_PreserveExistingHostConfiguration()
    {
        // Arrange
        var host = new HostConfig { NetworkMode = "existing-network" };
        var parameters = new CreateContainerParameters
        {
            HostConfig = host,
            Labels = new Dictionary<string, string> { ["existing"] = "retained" },
        };

        // Act
        GraphContainerPolicy.ConfigureMemory(parameters, GraphContainerPolicy.NativeMemoryBytes);

        // Assert
        Assert.Same(host, parameters.HostConfig);
        Assert.Equal("existing-network", parameters.HostConfig.NetworkMode);
        Assert.Equal(GraphContainerPolicy.NativeMemoryBytes, parameters.HostConfig.Memory);
        Assert.Equal(parameters.HostConfig.Memory, parameters.HostConfig.MemorySwap);
        Assert.Equal("retained", parameters.Labels["existing"]);
        Assert.Equal("bounded-v1", parameters.Labels["io.doka.graph.server-policy"]);
    }

    /// <summary>Native descriptor limits replace inherited defaults without mutating unrelated limits.</summary>
    [Theory]
    [InlineData(1024)]
    [InlineData(4096)]
    [InlineData(1_048_576)]
    public void ConfigureNativeLimits_NativeFileLimit_PreservesOtherReadOnlyLimits(
        long inherited
    )
    {
        // Arrange
        var other = new Ulimit
        {
            Name = "nproc",
            Soft = 64,
            Hard = 128,
        };

        var previous = new Ulimit
        {
            Name = "nofile",
            Soft = inherited,
            Hard = inherited,
        };

        var limits = Array.AsReadOnly<Ulimit>([other, previous, previous]);
        var host = new HostConfig
        {
            NetworkMode = "existing-network",
            Ulimits = limits,
        };

        var parameters = new CreateContainerParameters { HostConfig = host };

        // Act
        GraphContainerPolicy.ConfigureNativeLimits(parameters);

        // Assert
        Assert.Same(host, parameters.HostConfig);
        Assert.Equal("existing-network", host.NetworkMode);
        Assert.Equal(2, host.Ulimits.Count);
        Assert.Same(other, host.Ulimits[0]);
        Assert.Equal("nofile", host.Ulimits[1].Name);
        Assert.Equal(16_384, host.Ulimits[1].Soft);
        Assert.Equal(16_384, host.Ulimits[1].Hard);
        Assert.Equal(3, limits.Count);
        Assert.Equal(inherited, previous.Soft);
        Assert.Equal(inherited, previous.Hard);
    }

    /// <summary>An absent Host configuration receives the same explicit native descriptor budget.</summary>
    [Fact]
    public void ConfigureNativeLimits_NativeFileLimit_CreatesMissingHostConfiguration()
    {
        // Arrange
        var parameters = new CreateContainerParameters();

        // Act
        GraphContainerPolicy.ConfigureNativeLimits(parameters);

        // Assert
        var host = Assert.IsType<HostConfig>(parameters.HostConfig);
        var limit = Assert.Single(host.Ulimits);
        Assert.Equal("nofile", limit.Name);
        Assert.Equal(16_384, limit.Soft);
        Assert.Equal(16_384, limit.Hard);
    }

    /// <summary>Changing the joint native allowance must not multiply unrelated engine ceilings.</summary>
    [Fact]
    public void GraphContainerPolicy_EngineMemoryAllowances_RemainIndependent()
    {
        // Arrange
        const long gibibyte = 1024L * 1024 * 1024;

        // Act
        const long native = GraphContainerPolicy.NativeMemoryBytes;
        const long postgres = GraphContainerPolicy.PostgresMemoryBytes;
        const long sqlServer = GraphContainerPolicy.SqlServerMemoryBytes;

        // Assert
        Assert.Equal(2 * gibibyte, native);
        Assert.Equal(gibibyte, postgres);
        Assert.Equal(3 * gibibyte, sqlServer);
    }

    /// <summary>An invalid resource request fails before mutating the caller's existing configuration.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ConfigureMemory_InvalidMemoryBound_DoesNotMutateHostConfiguration(
        long bytes
    )
    {
        // Arrange
        var parameters = new CreateContainerParameters { HostConfig = new HostConfig { Memory = 42 } };

        // Act
        var failure = Record.Exception(() => GraphContainerPolicy.ConfigureMemory(parameters, bytes));

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(failure);
        Assert.Equal(42, parameters.HostConfig.Memory);
    }

    /// <summary>Every observed native setting participates in rejecting ignored or clamped startup options.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    public void ValidateMySqlFacts_ChangedNativeFact_IsRejected(
        int changed
    )
    {
        // Arrange
        long[] facts =
        [
            31_536_000, 100_000_000, 31_536_000, 31_536_000, 31_536_000, 134_217_728, 16_777_216, 128, 256, 400,
            16_384,
        ];

        facts[changed]--;

        // Act
        var failure = Record.Exception(() => GraphContainerPolicy.ValidateMySqlFacts(mariaDb: true, facts));

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
    }

    /// <summary>Both native families accept the complete effective profile, including the descriptor limit.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ValidateMySqlFacts_CompleteNativeFacts_AreAccepted(
        bool mariaDb
    )
    {
        // Arrange
        long[] facts =
        [
            31_536_000,
            mariaDb
                ? 100_000_000
                : 1_073_741_824,
            31_536_000, 31_536_000, 31_536_000, 134_217_728, 16_777_216, 128,
            mariaDb
                ? 256
                : 4000,
            mariaDb
                ? 400
                : 2000,
            16_384,
        ];

        // Act
        var failure = Record.Exception(() => GraphContainerPolicy.ValidateMySqlFacts(mariaDb, facts));

        // Assert
        Assert.Null(failure);
    }

    /// <summary>Reads a complete request header without introducing a clock-based observation deadline.</summary>
    private static async Task ReadHeadersAsync(
        StreamReader reader,
        CancellationToken cancellationToken
    )
    {
        string? line;

        do
        {
            line = await reader.ReadLineAsync(cancellationToken);
        } while (!string.IsNullOrEmpty(line));
    }

    /// <summary>Retains transport ownership until independent cancellation and request draining finish.</summary>
    private static async Task ObserveAndDrainAsync(
        TcpListener listener,
        Task pending,
        CancellationTokenSource cancellation,
        Func<StreamReader, CancellationToken, Task> observe,
        CancellationToken cancellationToken
    )
    {
        TcpClient? accepted = null;
        StreamReader? reader = null;
        Exception? primary = null;
        var cleanup = new List<Exception>();

        try
        {
            accepted = await listener.AcceptTcpClientAsync(cancellationToken);
            reader = new StreamReader(accepted.GetStream());
            await observe(reader, cancellationToken);
        }
        catch (Exception error)
        {
            primary = error;
        }

        // WHY: A failed accept/read must not leave the unlimited request alive. Keep its transport open
        // until cancellation is sent and the task is observed, independently of the observer's token.
        var cancellationFailure = Record.Exception(cancellation.Cancel);

        if (cancellationFailure is not null)
        {
            cleanup.Add(cancellationFailure);
        }

        var requestFailure = await Record.ExceptionAsync(async () => await pending);

        if (primary is null)
        {
            primary = requestFailure;
        }
        else if (requestFailure is not null
            && requestFailure is not OperationCanceledException
            && !ReferenceEquals(primary, requestFailure))
        {
            cleanup.Add(requestFailure);
        }

        // WHY: Both disposal attempts run before failures are collected in their original cleanup order.
        // ReSharper disable once LoopCanBeConvertedToQuery
        foreach (var failure in new[]
            {
                Record.Exception(() => reader?.Dispose()), Record.Exception(() => accepted?.Dispose()),
            })
        {
            if (failure is not null)
            {
                cleanup.Add(failure);
            }
        }

        if (cleanup.Count != 0)
        {
            if (primary is not null)
            {
                cleanup.Insert(0, primary);
            }

            throw new AggregateException("The Docker request probe and its recovery did not finish cleanly.", cleanup);
        }

        if (primary is not null)
        {
            ExceptionDispatchInfo
                .Capture(primary)
                .Throw();
        }
    }
}
