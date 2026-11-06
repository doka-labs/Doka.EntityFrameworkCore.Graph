namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWriteProtection
{
    /// <summary>Owns held private proof ranges and their column capabilities as one ordered lifetime.</summary>
    private sealed class ProofStorageCatalog
    {
        private readonly MySqlGraphWriteProtection _owner;
        private List<ProofStorage>? _proofStorages;

        public ProofStorageCatalog(
            MySqlGraphWriteProtection owner
        )
        {
            _owner = owner;
        }

        private MySqlGraphMutationScope Frame => _owner.Frame;

        internal async ValueTask PrepareAsync(
            GraphPrivateProofSchema.Binding expected,
            CancellationToken cancellationToken
        )
        {
            var actual = GraphPrivateProofSchema.Bind(_owner.Descriptor, expected.Owner);

            if (!ReferenceEquals(actual.Storage, expected.Storage))
            {
                throw Invariant("A private proof request differs from its actual declared storage owner.");
            }

            var range = await MySqlGraphPhysicalSource
                .AcquireAsync(
                    Frame,
                    actual.Source.Metadata,
                    _owner.ScopeValues(actual.Source),
                    cancellationToken)
                .ConfigureAwait(false);

            MySqlGraphNativeColumnFacts.ProtectedColumns? columns = null;
            var retained = false;

            try
            {
                columns = await MySqlGraphPrivateProofStorage
                    .RequireAsync(
                        Frame,
                        _owner._binding,
                        actual,
                        range,
                        cancellationToken)
                    .ConfigureAwait(false);

                Frame.Execution.Retain(1);
                retained = true;
                (_proofStorages ??= []).Add(new ProofStorage(actual, range, columns));
            }
            catch (Exception primary)
            {
                // WHY: Native domains borrow the held range. Revoke their owned observations before
                // releasing that range, including a later reservation or storage-container failure.
                var cleanup = GraphReadCleanup.Capture(columns, null);
                var failure = cleanup is null
                    ? primary
                    : MySqlGraphMutationCleanup.Append(Frame.Boundary, primary, cleanup);

                cleanup = GraphReadCleanup.Capture(range, null);

                if (cleanup is not null)
                {
                    failure = MySqlGraphMutationCleanup.Append(Frame.Boundary, failure, cleanup);
                }

                if (retained)
                {
                    failure = MySqlGraphMutationCleanup.Release(Frame.Boundary, Frame.Execution, 1, failure);
                }

                GraphReadCleanup.Throw(failure);

                throw;
            }
        }

        internal ProofStorage Require(
            GraphPrivateProofSchema.Binding expected
        )
        {
            _owner.Validate();
            var prepared = _proofStorages?.SingleOrDefault(storage =>
                ReferenceEquals(storage.Binding.Owner, expected.Owner));

            if (prepared is null
                || !ReferenceEquals(prepared.Binding.Storage, expected.Storage)
                || !ReferenceEquals(prepared.Binding.Source.Metadata, expected.Source.Metadata)
                || !prepared.Binding.Address.SequenceEqual(expected.Address)
                || !prepared.Binding.Components.SequenceEqual(expected.Components))
            {
                throw Invariant("The private proof table was not completely prepared before source inspection.");
            }

            prepared.Range.RequireCurrent(Frame);
            prepared.Columns.RequireCurrent(Frame);

            return prepared;
        }

        /// <summary>
        /// Revokes column capabilities before their borrowed ranges and releases retained accounting.
        /// </summary>
        internal Exception? Release(
            Exception? failure
        )
        {
            if (_proofStorages is not { } proofs)
            {
                return failure;
            }

            for (var index = proofs.Count - 1; index >= 0; index--)
            {
                var cleanup = GraphReadCleanup.Capture(proofs[index].Columns, null);

                if (cleanup is not null)
                {
                    failure = MySqlGraphMutationCleanup.Append(Frame.Boundary, failure, cleanup);
                }

                cleanup = GraphReadCleanup.Capture(proofs[index].Range, null);

                if (cleanup is not null)
                {
                    failure = MySqlGraphMutationCleanup.Append(Frame.Boundary, failure, cleanup);
                }
            }

            failure = MySqlGraphMutationCleanup.Release(Frame.Boundary, Frame.Execution, proofs.Count, failure);
            proofs.Clear();
            _proofStorages = null;

            return failure;
        }
    }
}
