namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphWriteProtection
{
    internal MySqlGraphPrivateProofInitializationScope? Initialization { get; }
    internal ProtectedRow? MappedVersionBefore { get; set; }
    internal ProtectedRow? MappedInstanceVersionBefore { get; set; }
    internal ProtectedRow? PrivateInstanceBefore { get; set; }

    internal ValueTask<ProtectedRow?> ReloadVersionOwnerAsync(
        ProtectedRow before,
        CancellationToken cancellationToken
    ) => CaptureVersionInstanceAsync(before.Source, SourceCapturePhase.CurrentReadback, cancellationToken);

    private ValueTask<ProtectedRow?> CaptureVersionInstanceAsync(
        GraphSourceDescriptor source,
        SourceCapturePhase phase,
        CancellationToken cancellationToken
    )
    {
        if (source.Kind is not GraphSourceKind.Instance)
        {
            throw Invariant("A complete instance version requires its actual instance source.");
        }

        var root = SourceWitnesses.BindScope(source, MySqlGraphWriterLock.Share);

        return CaptureRootAsync(source, root, phase, cancellationToken);
    }

    /// <summary>Records a private scalar effect while authoritative source populations remain unchanged.</summary>
    internal void BeforePrivateProofEffect()
    {
        Validate();
        _boundary.RecordPossibleEffect();
    }

    // WHY: This is an identity token whose owner type differs per caller; it is only compared by reference.
    internal static ValueTask<MySqlGraphWriteProtection> InitializeVersionProtectionAsync<TGraphKey>(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        TGraphKey key,
        object operation,
        MySqlGraphPrivateProofInitializationScope initialization,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull => CreateAsync(
        frame,
        binding,
        GraphInstanceKey.Of(key),
        operation,
        AcquisitionKind.Inspection,
        cancellationToken,
        null,
        GraphPrivateProofSchema.RequiredSources(binding.Descriptor),
        MySqlGraphVersions.PrivateStorage(binding.Descriptor),
        initialization: initialization);

    /// <summary>Borrows the existing owner without granting disposal of its protection or Host scope.</summary>
    internal MaintenanceScope BorrowVersionScope()
    {
        Validate();

        return new MaintenanceScope(this, borrowed: true);
    }

    /// <summary>Resolves the actual instance source row under the already held graph scope.</summary>
    internal async ValueTask<ProtectedRow?> VersionInstanceAsync(
        CancellationToken cancellationToken
    )
    {
        ProtectedRow? result = null;

        // WHY: VersionInstanceAsync walks Descriptor.Sources in stored order, completing each native operation before
        // advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < Descriptor.Sources.Count; index++)
        {
            var source = Descriptor.Sources[index];
            if (source.Kind is not GraphSourceKind.Instance)
            {
                continue;
            }

            var row = await CaptureVersionInstanceAsync(
                    source,
                    SourceCapturePhase.BeforeSource,
                    cancellationToken)
                .ConfigureAwait(false);

            if (row is not null)
            {
                if (result is not null)
                {
                    throw Invariant("The complete instance proof resolves to more than one owner.");
                }

                result = row;
            }
        }

        return result;
    }
}
