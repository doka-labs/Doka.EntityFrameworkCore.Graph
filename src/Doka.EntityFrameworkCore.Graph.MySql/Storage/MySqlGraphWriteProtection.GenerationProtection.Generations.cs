namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWriteProtection
{
    internal sealed partial class GenerationProtection
    {
        private async Task ReadGenerationsAsync(
            ulong? allowTarget,
            CancellationToken cancellationToken
        )
        {
            var table = _owner._tables[GraphAdjacencyTableRole.Generation];
            var scope = _owner.ScopeValues(table);
            await MySqlGraphNativeIndexQualification
                .QualifyIndexAsync(
                    _owner.Frame,
                    table,
                    scope.Keys.ToArray(),
                    cancellationToken)
                .ConfigureAwait(false);

            List<MySqlGraphParameter> parameters = [];
            var sql = $$"""
                SELECT {{
                    Column(table, table.Property("Generation"))
                }}, {{
                    Column(table, table.Property("ShapeFormat"))
                }}, {{
                    Column(table, table.Property("ShapeDigest"))
                }}, {{
                    Column(table, table.Property("CoverageValidated"))
                }}, OCTET_LENGTH({{
                    Column(table, table.Property("ShapeDocument"))
                }}), {{
                    Column(table, table.Property("ShapeDocument"))
                }} FROM {{TableAddress(table)}}
                 FORCE INDEX ({{_owner.Quote("PRIMARY")}}) WHERE {{Match(table, scope, parameters)}} ORDER BY
                 {{
                     Column(table, table.Property("Generation"))
                 }} LOCK IN SHARE MODE
                """;

            var shape = _owner.Shape;
            var buffer = new byte[1024];
            _owner.Frame.Execution.Release(
                (long)_generations.Count
                + (_generationObservations?.Count ?? 0)
                + (_retiringOnlineGenerations?.Count ?? 0));

            _generations.Clear();
            _generationObservations?.Clear();
            _retiringOnlineGenerations?.Clear();

            RelationalDataReader? reader = null;
            Exception? failure = null;

            try
            {
                reader = await MySqlGraphCommand
                    .ReadAsync(
                        _owner.Frame.Lease,
                        _owner.Frame.Execution,
                        sql,
                        parameters,
                        cancellationToken)
                    .ConfigureAwait(false);

                while (await reader
                    .DbDataReader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    _owner.Frame.Execution.AcquireTransition();
                    CaptureGeneration(reader.DbDataReader, shape, buffer, allowTarget, cancellationToken);
                }
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            failure = await MySqlGraphMutationCleanup
                .DisposeAsync(_owner.Frame.Boundary, reader, failure)
                .ConfigureAwait(false);

            GraphReadCleanup.Throw(failure);

            _owner.Frame.Validate(cancellationToken);
        }

        /// <summary>Classifies one retained generation and captures only its actually admitted participation.</summary>
        private void CaptureGeneration(
            DbDataReader reader,
            GraphRelationalAdjacencyShape shape,
            byte[] buffer,
            ulong? allowTarget,
            CancellationToken cancellationToken
        )
        {
            var generation = reader.GetFieldValue<ulong>(0);
            var format = reader.GetInt32(1);
            var coverage = reader.GetByte(3);
            var length = Convert.ToInt64(reader.GetValue(4), CultureInfo.InvariantCulture);

            // WHY: Cleaning owns every retired row after committed activation. Those rows may
            // already be partially deleted and cannot remain complete writer/validation targets.
            // The active generation still passes every original shape and coverage check below.
            if (GraphAdjacencyMaintenance.ClassifyGeneration(
                    generation,
                    allowTarget,
                    _onlineCleanup
                        ? ActiveGeneration
                        : null) is GraphAdjacencyGenerationParticipation.Retiring)
            {
                _owner.Frame.Execution.Retain(1);
                (_retiringOnlineGenerations ??= []).Add(generation);

                return;
            }

            // WHY: Check the complete document and format, not a self-consistent digest. Its
            // expected byte length also bounds this consumer's explicit document materialization.
            var shapeMatches = format == shape.Format
                && length == _owner.Shape.Document.Length
                && SameStoredBytes(reader, 2, _owner.Shape.Digest, buffer, cancellationToken)
                && SameStoredBytes(reader, 5, _owner.Shape.Document, buffer, cancellationToken);

            if (_owner._acquisitionKind is AcquisitionKind.Online
                && (generation == 0
                    || !shapeMatches
                    || (coverage != 1 && (generation != allowTarget || coverage != 0))))
            {
                throw Invariant("An online generation lost its shape or complete retained coverage.");
            }

            if (_owner._acquisitionKind is AcquisitionKind.Inspection
                or AcquisitionKind.Rebuild
                or AcquisitionKind.Online)
            {
                _owner.Frame.Execution.Retain(1);
                (_generationObservations ?? throw Invariant("Maintenance observation ownership is absent."))
                    .Add(new GenerationObservation(generation, shapeMatches, coverage));

                if (generation == 0
                    || !shapeMatches)
                {
                    return;
                }
            }
            else if (generation == 0
                || !shapeMatches
                || (coverage != 1 && (generation != allowTarget || coverage != 0)))
            {
                throw Invariant(
                    "A retained adjacency generation has incompatible shape or incomplete coverage.");
            }

            _owner.Frame.Execution.Retain(1);
            _generations.Add(generation);
        }

        private bool SameStoredBytes(
            DbDataReader reader,
            int ordinal,
            byte[] expected,
            byte[] buffer,
            CancellationToken cancellationToken
        )
        {
            if (reader.GetBytes(ordinal, 0, null, 0, 0) != expected.LongLength)
            {
                return false;
            }

            var offset = 0;

            while (offset < expected.Length)
            {
                _owner.Frame.Execution.Checkpoint(cancellationToken);
                var maximum = Math.Min(buffer.Length, expected.Length - offset);
                var read = checked((int)reader.GetBytes(ordinal, offset, buffer, 0, maximum));

                if (read <= 0
                    || read > maximum
                    || !buffer
                        .AsSpan(0, read)
                        .SequenceEqual(expected.AsSpan(offset, read)))
                {
                    return false;
                }

                offset += read;
            }

            return true;
        }

        /// <summary>Allocates one fresh unvalidated target using the locked native counter and exact
        /// predecessor.</summary>
        internal async Task AllocateTargetAsync(
            CancellationToken cancellationToken
        )
        {
            Validate();

            if (_owner._acquisitionKind is not (AcquisitionKind.Bootstrap
                or AcquisitionKind.Rebuild
                or AcquisitionKind.Online))
            {
                throw Invariant("Target allocation requires its native rebuild or online acquisition.");
            }

            if (_owner.Descriptor.Adjacency is null)
            {
                throw Unsupported("A protected adjacency rebuild requires an explicitly configured adjacency layout.");
            }

            var header = _owner._tables[GraphAdjacencyTableRole.Scope];
            var scope = _owner.ScopeValues(header);
            using var current = await _owner
                    .ReadSingleAsync(header, scope, update: true, cancellationToken)
                    .ConfigureAwait(false)
                ?? throw Invariant("The protected bootstrap lost its actual scope anchor.");

            var generation = (ulong)current.Value("NextGeneration")!;

            GraphAdjacencyMaintenance.RequireGenerationCounter(generation, ulong.MaxValue);

            // WHY: Check the candidate allocation against every retained generation before writing the new target.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var generationIndex = 0; generationIndex < _generations.Count; generationIndex++)
            {
                var retained = _generations[generationIndex];

                GraphAdjacencyMaintenance.RequireAllocationAfterRetained(retained, generation);
            }

            var target = _owner._tables[GraphAdjacencyTableRole.Generation];
            var values = GraphAdjacencyMaintenance.GenerationRow(
                _owner.ScopeValues(target),
                new MySqlGraphAdjacencyColumns(target),
                generation,
                _owner.Shape);

            BootstrapChangedState = true;
            await _owner
                .InsertAsync(target, values, cancellationToken)
                .ConfigureAwait(false);

            List<MySqlGraphParameter> parameters = [];
            var assignments = GraphAdjacencyMaintenance.TargetAllocation(
                new MySqlGraphAdjacencyColumns(header),
                generation,
                _owner.Shape,
                _owner.Descriptor.Adjacency.Declaration.OnlineRebuild);

            var set = Assign(header, assignments, parameters);
            scope.Add(header.Property("NextGeneration"), generation);
            scope.Add(header.Property("TargetGeneration"), null);
            var sql = $$"""
                UPDATE {{TableAddress(header)}} SET {{set}} WHERE {{Match(header, scope, parameters)}}
                """;

            _owner.BeforeEffect();
            var affected = await MySqlGraphCommand
                .ExecuteAsync(
                    _owner.Frame.Lease,
                    _owner.Frame.Execution,
                    sql,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            if (affected != 1)
            {
                throw Invariant("The protected bootstrap could not acquire its exact target tuple.");
            }

            TargetGeneration = generation;
            await ReadGenerationsAsync(generation, cancellationToken)
                .ConfigureAwait(false);
        }

        /// <summary>Rejects a generation that is not in this handle's actual validated retained/owned-target
        /// set.</summary>
        internal void RequireGeneration(
            ulong generation
        )
        {
            Validate();

            if (generation == 0
                || !_generations.Contains(generation))
            {
                throw Invariant("The requested generation does not belong to this actual protected operation.");
            }
        }

        /// <summary>Describes an actually observed retained generation without granting coverage.</summary>
        internal sealed record GenerationObservation(
            ulong Generation,
            bool ShapeMatches,
            byte Coverage
        );
    }
}
