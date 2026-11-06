namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Completes a genuine instance range read before test-owned effects or EF child participation.</summary>
internal static class GraphMutationProtectionFixture
{
    /// <summary>Drains and closes the actual mapped instance range before establishing its rollback boundary.</summary>
    internal static async Task ProtectAsync(
        MySqlGraphMutationScope frame,
        CancellationToken cancellationToken
    )
    {
        var context = frame.Lease.Context;
        var source = frame.Binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Instance);
        var key = source.GraphKey!.Properties.Single()
            .Metadata;

        var table = new MySqlGraphMutationTable(source.Metadata, context.GetService<ISqlGenerationHelper>());
        var read = await MySqlGraphNativeProtectionRead.OpenAsync(
            frame,
            table,
            null,
            new Dictionary<IProperty, object?> { [key] = 7L },
            "PRIMARY",
            MySqlGraphWriterLock.Update,
            cancellationToken);

        try
        {
            var native = read.RequireNativeReader();

            while (await native.ReadAsync(cancellationToken))
            {
                frame.Execution.AcquireTransition();
            }

            if (await native.NextResultAsync(cancellationToken))
            {
                throw new InvalidOperationException("The genuine native protection returned another result.");
            }

            await read.DisposeAsync();
            await read.CompleteAsync(cancellationToken);
        }
        catch (Exception primary)
        {
            await MySqlGraphMutationCleanup.DisposeAsync(frame.Boundary, read, primary);

            throw;
        }
    }
}
