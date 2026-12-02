namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

// WHY: Releasing it runs database I/O (closing its contexts, clearing the pool and dropping the database), which this
// code performs only through asynchronous APIs; a synchronous Dispose could only block on that I/O.
/// <summary>Owns one database and only the contexts and connection pools created for that unique database.</summary>
internal sealed partial class NativeDatabase : IAsyncDisposable
{
    private readonly bool _accessRuleFilter;
    private readonly Action<ModelBuilder> _configure;
    private readonly List<DbContext> _contexts = [];
    private readonly Lock _gate = new();
    private readonly bool _hostFilters;
    private readonly HashSet<string> _pools = new(StringComparer.Ordinal);
    private readonly Action<NativeDatabase> _removed;
    private readonly MariaDbGraphServer _server;
    private readonly NativeServiceProviderOwner _serviceProviders;
    private int _disposed;

    internal NativeDatabase(
        MariaDbGraphServer server,
        string name,
        Action<ModelBuilder> configure,
        bool hostFilters,
        bool accessRuleFilter,
        Action<NativeDatabase> removed,
        NativeServiceProviderOwner serviceProviders
    )
    {
        _server = server;
        Name = name;
        _configure = configure;
        _hostFilters = hostFilters;
        _accessRuleFilter = accessRuleFilter;
        _removed = removed;
        _serviceProviders = serviceProviders;
    }

    internal NativeCommandProbe Probe { get; } = new();
    internal IReadOnlyList<NativeCommandObservation> SchemaCommands { get; set; } = [];
}
