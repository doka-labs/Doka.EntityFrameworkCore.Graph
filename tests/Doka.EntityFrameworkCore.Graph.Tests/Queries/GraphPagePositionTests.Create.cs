namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphPagePositionTests
{
    [Fact]
    public void Create_QueryPositionBinding_IncludesStableScalarStaticFieldValues()
    {
        // Arrange
        StaticInput.Limit = 7;
        Expression<Func<long, bool>> condition = value => value < StaticInput.Limit;
        var original = GraphQueryFingerprint.Create("definition/store/instance/view", [condition], []);

        // Act
        StaticInput.Limit = 8;
        var changed = GraphQueryFingerprint.Create("definition/store/instance/view", [condition], []);

        // Assert
        Assert.NotEqual(original, changed);
    }

    [Fact]
    public void Create_QueryPositionBinding_RejectsUnknownStaticObjectContent()
    {
        // Arrange
        Expression<Func<object>> condition = () => StaticInput.Unsupported;

        // Act
        var failure = Record.Exception(() => GraphQueryFingerprint.Create(
            "definition/store/instance/view",
            [condition],
            []));

        // Assert
        Assert.IsType<FormatException>(failure);
    }

    [Theory]
    [InlineData("assignment")]
    [InlineData("list")]
    [InlineData("nested")]
    public void Create_QueryBinding_PreservesMemberInitializationDestinations(
        string shape
    )
    {
        // Arrange
        var pair = BindingShapes(shape);

        // Act
        var first = GraphQueryFingerprint.Create("definition", [pair.First], []);
        var second = GraphQueryFingerprint.Create("definition", [pair.Second], []);

        // Assert
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void Create_QueryBinding_RejectsUnknownObjectsWithoutInvokingTheirGetters()
    {
        // Arrange
        var input = new OpaqueInput();
        var expression = Expression.Lambda(Expression.Constant(input));

        // Act
        var failure = Record.Exception(() => GraphQueryFingerprint.Create("definition", [expression], []));

        // Assert
        Assert.IsType<FormatException>(failure);
        Assert.Equal(0, input.GetterReads);
    }

    [Fact]
    public void Create_QueryBinding_RejectsCustomEnumerationBeforeItsFirstMove()
    {
        // Arrange
        var input = new ThrowingSequence();
        Expression<Func<IEnumerable<long>>> expression = () => input;

        // Act
        var failure = Record.Exception(() => GraphQueryFingerprint.Create("definition", [expression], []));

        // Assert
        Assert.IsType<FormatException>(failure);
        Assert.Equal(0, input.Moves);
    }

    [Fact]
    public void Create_QueryBinding_RejectsCapturedHostQueryWithoutDatabaseIo()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => model
            .Entity<BindingHost>()
            .HasKey(row => row.Id));

        var hosts = context.Set<BindingHost>();
        Expression<Func<long, bool>> expression = value => hosts.Any(row => row.Id == value);

        // Act
        var failure = Record.Exception(() => GraphQueryFingerprint.Create("definition", [expression], []));

        // Assert
        Assert.IsType<FormatException>(failure);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }

    [Fact]
    public void Create_QueryBinding_PreservesClosedCollectionsAndIgnoresHashsetInsertionOrder()
    {
        // Arrange
        IEnumerable<long> input = new HashSet<long>
        {
            1,
            long.MaxValue,
        };

        // WHY: The same expression is fingerprinted before and after replacing its source to verify live value capture.
        // ReSharper disable once AccessToModifiedClosure
        Expression<Func<IEnumerable<long>>> expression = () => input;
        var original = GraphQueryFingerprint.Create("definition", [expression], []);
        object[] sequences =
        [
            new[] { 1, long.MaxValue }, new List<long>
            {
                1,
                long.MaxValue,
            },
        ];

        // Act
        input = new HashSet<long>
        {
            long.MaxValue,
            1,
        };

        var reordered = GraphQueryFingerprint.Create("definition", [expression], []);
        var hashes = sequences
            .Select(sequence => GraphQueryFingerprint.Create(
                "definition",
                [Expression.Lambda(Expression.Constant(sequence))],
                []))
            .ToArray();

        // Assert
        Assert.Equal(original, reordered);
        Assert.All(hashes, Assert.NotEmpty);
    }
}
