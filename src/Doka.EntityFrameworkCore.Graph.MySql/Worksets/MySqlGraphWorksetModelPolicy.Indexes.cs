namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWorksetModelPolicy
{
    private static async Task RequireIndexesAsync(
        MySqlGraphSession session,
        IEntityType entity,
        bool continuation,
        CancellationToken cancellationToken,
        bool exactInventory = false
    )
    {
        var scan = new IndexScan(entity, continuation, exactInventory, session.RuntimeFacts.IsMariaDb);
        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            reader = await MySqlGraphCommand
                .ReadAsync(
                    session,
                    IndexInventorySql(exactInventory, session.RuntimeFacts.IsMariaDb),
                    TableParameters(session, entity),
                    cancellationToken)
                .ConfigureAwait(false);

            while (await reader
                .DbDataReader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                scan.Accept(reader.DbDataReader);
            }

            scan.Observe();
        }
        catch (Exception original)
        {
            failure = original;
        }

        // WHY: Native reader disposal must retain an earlier observation or cancellation failure.
        failure = await GraphReadCleanup
            .CaptureAsync(reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        session.Validate(cancellationToken);
        scan.RequireComplete();
    }

    private static string IndexInventorySql(
        bool exactInventory,
        bool mariaDb
    ) => $$"""
        SELECT INDEX_NAME, SEQ_IN_INDEX, COLUMN_NAME, SUB_PART, NON_UNIQUE, INDEX_TYPE,
         COLLATION{{
             (exactInventory
                 ? $$"""
                 , {{
                     (mariaDb
                         ? "IGNORED"
                         : "IS_VISIBLE")
                 }}
                 """
                 : "")
         }} FROM information_schema.STATISTICS WHERE TABLE_SCHEMA =
         COALESCE(@schema, DATABASE()) AND TABLE_NAME = @table ORDER BY INDEX_NAME,
         SEQ_IN_INDEX
        """;

    /// <summary>Scans one table's native index statistics for the identity, continuation and exact inventory.</summary>
    private sealed class IndexScan
    {
        private readonly bool _continuation;
        private readonly bool _exactInventory;
        private readonly Dictionary<string, (string[] Columns, bool Unique)> _expected = new(StringComparer.Ordinal);
        private readonly string[] _identity;
        private readonly bool _mariaDb;
        private readonly Dictionary<string, int> _observed = new(StringComparer.Ordinal);
        private readonly string[] _order;
        private int _count;
        private bool _fullUniqueBtree = true;
        private string? _indexName;
        private bool _orderFound;
        private bool _orderMatches = true;
        private bool _primaryFound;
        private bool _primaryMatches = true;

        internal IndexScan(
            IEntityType entity,
            bool continuation,
            bool exactInventory,
            bool mariaDb
        )
        {
            var table = StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema());
            var primary = entity.FindPrimaryKey()!.Properties;
            _identity = primary
                .Select(property => property.GetColumnName(table)!)
                .ToArray();

            _order = ContinuationKey(entity, primary, continuation)
                .Select(property => property.GetColumnName(table)!)
                .ToArray();

            _continuation = continuation;
            _exactInventory = exactInventory;
            _mariaDb = mariaDb;
            _orderFound = !continuation;

            if (exactInventory)
            {
                AddExpected(entity, table);
            }
        }

        internal void Accept(
            DbDataReader data
        )
        {
            var name = data.GetString(0);

            if (_indexName is not null
                && !StringComparer.Ordinal.Equals(name, _indexName))
            {
                Observe();
                _count = 0;
                _primaryMatches = true;
                _orderMatches = true;
                _fullUniqueBtree = true;
            }

            _indexName = name;

            // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter does
            // not block; the async overload would only add a state machine per cell.
            // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
            var column = data.IsDBNull(2)
                ? null
                : data.GetString(2);

            if (_exactInventory)
            {
                RequireExpected(data, name, column);
            }

            _primaryMatches &= _count < _identity.Length && StringComparer.Ordinal.Equals(column, _identity[_count]);
            _orderMatches &= _count < _order.Length && StringComparer.Ordinal.Equals(column, _order[_count]);
            _fullUniqueBtree &= data.GetInt32(1) == _count + 1
                && data.IsDBNull(3)
                && data.GetInt32(4) == 0
                && StringComparer.OrdinalIgnoreCase.Equals(data.GetString(5), "BTREE")
                && !data.IsDBNull(6)
                && data.GetString(6) == "A";

            _count++;
        }

        internal void Observe()
        {
            _primaryFound |= _indexName == "PRIMARY"
                && _fullUniqueBtree
                && _primaryMatches
                && _count == _identity.Length;

            _orderFound |= _continuation && _fullUniqueBtree && _orderMatches && _count == _order.Length;
        }

        internal void RequireComplete()
        {
            if (!_primaryFound
                || !_orderFound)
            {
                throw Unsupported(
                    "The installed schema does not prove its complete full-value identity and continuation.");
            }

            if (_exactInventory
                && _expected.Any(index =>
                    _observed.GetValueOrDefault(index.Key) != index.Value.Columns.Length))
            {
                throw Unsupported("An installed result index is missing from its actual native inventory.");
            }
        }

        private static IReadOnlyList<IProperty> ContinuationKey(
            IEntityType entity,
            IReadOnlyList<IProperty> primary,
            bool continuation
        ) => continuation
            ? entity
                .GetIndexes()
                .SingleOrDefault(index => index.IsUnique)
                ?.Properties
            ?? (primary[^1].Name == "Sequence"
                ? primary
                : throw Unsupported("An installed workset lost its declared unique continuation."))
            : [];

        private void AddExpected(
            IEntityType entity,
            StoreObjectIdentifier table
        )
        {
            _expected.Add("PRIMARY", (_identity, true));

            foreach (var index in entity.GetIndexes())
            {
                _expected.Add(
                    index.GetDatabaseName()!,
                    (index
                        .Properties
                        .Select(property =>
                            property.GetColumnName(table)!)

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray(), index.IsUnique));
            }
        }

        // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter does
        // not block; the async overload would only add a state machine per cell.
        // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
        private void RequireExpected(
            DbDataReader data,
            string name,
            string? column
        )
        {
            var position = _observed.GetValueOrDefault(name);

            if (!_expected.TryGetValue(name, out var declaration)
                || position >= declaration.Columns.Length
                || column != declaration.Columns[position]
                || data.GetInt32(1) != position + 1
                || !data.IsDBNull(3)
                || data.GetInt32(4) == 0 != declaration.Unique
                || data.GetString(5) != "BTREE"
                || data.IsDBNull(6)
                || data.GetString(6) != "A"
                || data.IsDBNull(7)
                || data.GetString(7)
                != (_mariaDb
                    ? "NO"
                    : "YES"))
            {
                throw Unsupported("An installed result index differs from its exact full-value inventory.");
            }

            _observed[name] = position + 1;
        }
    }
}
