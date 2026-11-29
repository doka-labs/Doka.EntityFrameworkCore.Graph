namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks converter-aware clock operands against the qualified native parameter codecs.</summary>
public sealed class GraphNodeIndexClockInputTests
{
    /// <summary>Normalizes provider clocks without losing model converters or changing unrelated providers.</summary>
    [Theory]
    [InlineData("Doka.EntityFrameworkCore.MySql", false, -1)]
    [InlineData("Doka.EntityFrameworkCore.MySql", true, -1)]
    [InlineData("Npgsql.EntityFrameworkCore.PostgreSQL", false, -1)]
    [InlineData("Npgsql.EntityFrameworkCore.PostgreSQL", true, 9)]
    [InlineData("Microsoft.EntityFrameworkCore.Sqlite", false, 0)]
    [InlineData("Microsoft.EntityFrameworkCore.Sqlite", true, 0)]
    public void NormalizeInput_ConverterProviderClock_UsesTransportQuantum(
        string providerName,
        bool beforeEpoch,
        int adjustment
    )
    {
        // Arrange
        using var context = new ClockContext();
        var property = context.Model.FindEntityType(typeof(ClockRow))!.FindProperty(nameof(ClockRow.Ticks))!;
        var descriptor = new GraphKeyDescriptor(
            typeof(long),
            [new GraphPropertyDescriptor(property, [])],
            null,
            null,
            null,
            canonicalPaths: [[]]);

        var value = new DateTime(
            beforeEpoch
                ? 1999
                : 2026,
            1,
            1,
            12,
            0,
            0,
            DateTimeKind.Utc).AddTicks(1);

        object?[] values = [value.Ticks];

        // Act
        GraphNodeIndexKeyOrder.NormalizeInput(descriptor, values, providerName);

        // Assert
        Assert.Equal(value.Ticks + adjustment, Assert.IsType<long>(values[0]));
    }

    /// <summary>Uses the microsecond parameter quantum for signed durations and time-of-day provider values.</summary>
    [Theory]
    [InlineData("Doka.EntityFrameworkCore.MySql", false)]
    [InlineData("Doka.EntityFrameworkCore.MySql", true)]
    [InlineData("Npgsql.EntityFrameworkCore.PostgreSQL", false)]
    [InlineData("Npgsql.EntityFrameworkCore.PostgreSQL", true)]
    [InlineData("Microsoft.EntityFrameworkCore.Sqlite", false)]
    [InlineData("Microsoft.EntityFrameworkCore.Sqlite", true)]
    public void NormalizeInput_NativeTimeFamily_PreservesSignedTruncation(
        string providerName,
        bool negative
    )
    {
        // Arrange
        using var context = new ClockContext();
        var entity = context.Model.FindEntityType(typeof(ClockRow))!;
        var time = entity.FindProperty(nameof(ClockRow.Time))!;
        var duration = entity.FindProperty(nameof(ClockRow.Duration))!;
        var timeKey = new GraphKeyDescriptor(
            typeof(TimeOnly),
            [new GraphPropertyDescriptor(time, [])],
            null,
            null,
            null,
            canonicalPaths: [[]]);

        var durationKey = new GraphKeyDescriptor(
            typeof(TimeSpan),
            [new GraphPropertyDescriptor(duration, [])],
            null,
            null,
            null,
            canonicalPaths: [[]]);

        object?[] timeValues = [new TimeOnly(123456789)];
        object?[] durationValues =
        [
            TimeSpan.FromTicks(
                negative
                    ? -123456789
                    : 123456789),
        ];

        var fineTicks = providerName is "Microsoft.EntityFrameworkCore.Sqlite"
            ? 123456789L
            : 123456780L;

        // Act
        GraphNodeIndexKeyOrder.NormalizeInput(timeKey, timeValues, providerName);
        GraphNodeIndexKeyOrder.NormalizeInput(durationKey, durationValues, providerName);

        // Assert
        Assert.Equal(
            fineTicks,
            Assert.IsType<TimeOnly>(timeValues[0])
                .Ticks);

        Assert.Equal(
            negative
                ? -fineTicks
                : fineTicks,
            Assert.IsType<TimeSpan>(durationValues[0])
                .Ticks);
    }

    /// <summary>Provides one explicitly converted clock without opening a native connection.</summary>
    public sealed class ClockContext : DbContext
    {
        /// <inheritdoc />
        protected override void OnConfiguring(
            DbContextOptionsBuilder optionsBuilder
        ) => optionsBuilder.UseSqlite("Data Source=:memory:");

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            modelBuilder
                .Entity<ClockRow>()
                .HasKey(row => row.Id);

            modelBuilder
                .Entity<ClockRow>()
                .Property(row => row.Ticks)
                .HasConversion(value => new DateTime(value, DateTimeKind.Utc), value => value.Ticks)
                .HasColumnType("timestamp");

            modelBuilder
                .Entity<ClockRow>()
                .Property(row => row.Time)
                .HasColumnType("time");

            modelBuilder
                .Entity<ClockRow>()
                .Property(row => row.Duration)
                .HasColumnType("time");
        }
    }

    /// <summary>Retains a model integer whose selected native representation is a clock.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ClockRow
    {
        /// <summary>Gets or sets the mapped identity.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the model clock ticks.</summary>
        public long Ticks { get; set; }

        /// <summary>Gets or sets the time-of-day provider value.</summary>
        public TimeOnly Time { get; set; }

        /// <summary>Gets or sets the signed provider duration.</summary>
        public TimeSpan Duration { get; set; }
    }
}
