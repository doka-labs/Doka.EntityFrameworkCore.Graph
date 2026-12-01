namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

// WHY: Releasing it runs database I/O (dropping the fixture database), which this code performs only through
// asynchronous APIs; a synchronous Dispose could only block on that I/O.
/// <summary>Owns one fixed native database for read-basis experiments, without a production writer.</summary>
internal sealed partial class WriterReadBasisFixture : IAsyncDisposable
{
    internal static readonly Guid PrimaryNodeId = new("11111111-1111-1111-1111-111111111111");
    internal static readonly Guid SecondaryNodeId = new("22222222-2222-2222-2222-222222222222");
    internal static readonly Guid DisabledNodeId = new("33333333-3333-3333-3333-333333333333");
    internal static readonly Guid DeletedNodeId = new("44444444-4444-4444-4444-444444444444");
    internal static readonly Guid OtherTenantNodeId = new("55555555-5555-5555-5555-555555555555");
    internal static readonly Guid InsertedNodeId = new("66666666-6666-6666-6666-666666666666");

    private static readonly string[] s_nodeColumns =
    [
        nameof(WriterReadNode.StorageId), nameof(WriterReadNode.GraphId), nameof(WriterReadNode.PublicId),
        nameof(WriterReadNode.TenantId), nameof(WriterReadNode.Enabled), nameof(WriterReadNode.Deleted),
        nameof(WriterReadNode.Version), nameof(WriterReadNode.Payload),
    ];

    private WriterReadBasisFixture(
        NativeDatabase database
    )
    {
        Database = database;
    }
}
