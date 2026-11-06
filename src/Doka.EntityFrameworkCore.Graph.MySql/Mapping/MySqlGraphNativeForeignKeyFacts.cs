namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>
/// Shares only native FK row decoding and complete tuple agreement, never catalog visibility authority.
/// </summary>
internal static class MySqlGraphNativeForeignKeyFacts
{
    internal const string SelectSql = "SELECT k.CONSTRAINT_NAME,k.ORDINAL_POSITION,k.COLUMN_NAME,"
        + "k.REFERENCED_TABLE_SCHEMA,k.REFERENCED_TABLE_NAME,k.REFERENCED_COLUMN_NAME,"
        + "r.UPDATE_RULE,r.DELETE_RULE,r.MATCH_OPTION "
        + "FROM information_schema.KEY_COLUMN_USAGE AS k INNER JOIN information_schema.REFERENTIAL_CONSTRAINTS "
        + "AS r ON r.CONSTRAINT_SCHEMA=k.CONSTRAINT_SCHEMA AND r.TABLE_NAME=k.TABLE_NAME "
        + "AND r.CONSTRAINT_NAME=k.CONSTRAINT_NAME WHERE k.TABLE_SCHEMA=COALESCE(@schema,DATABASE()) "
        + "AND k.TABLE_NAME=@table AND k.REFERENCED_TABLE_NAME IS NOT NULL "
        + "ORDER BY k.CONSTRAINT_NAME,k.ORDINAL_POSITION";

    /// <summary>Reads only the original nine native scalar fields, preserving native getter failures.</summary>
    internal static Row Decode(
        MySqlDataReader data
    )
    {
        if (data.FieldCount != 9)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The genuine native relationship inventory returned an unexpected projection.");
        }

        return new Row(
            data.GetString(0),
            data.GetInt32(1),
            data.GetString(2),
            data.GetString(3),
            data.GetString(4),
            data.GetString(5),
            data.GetString(6),
            data.GetString(7),
            data.GetString(8));
    }

    /// <summary>Uses the same physical delete rules as the existing private-schema qualifier.</summary>
    internal static string? DeleteRule(
        DeleteBehavior rule
    ) => rule switch
    {
        DeleteBehavior.Cascade => "CASCADE",
        DeleteBehavior.SetNull => "SET NULL",
        DeleteBehavior.Restrict
            or DeleteBehavior.NoAction
            or DeleteBehavior.ClientSetNull
            or DeleteBehavior.ClientCascade
            or DeleteBehavior.ClientNoAction => "RESTRICT",
        _ => null,
    };

    private static string Rule(
        string value
    ) => value is "NO ACTION"
        ? "RESTRICT"
        : value;

    internal readonly record struct Row(
        string Name,
        int Position,
        string Column,
        string PrincipalSchema,
        string PrincipalTable,
        string PrincipalColumn,
        string UpdateRule,
        string DeleteRule,
        string MatchOption
    );

    /// <summary>Retains the complete native model tuple already bound by the actual consumer.</summary>
    internal sealed record Expected(
        IReadOnlyList<string> Dependent,
        string Schema,
        string Table,
        IReadOnlyList<string> Principal,
        string Delete
    );

    internal enum Agreement : byte
    {
        Accepted,
        UnknownConstraint,
        DifferentTuple,
    }

    /// <summary>Groups visible native rows; an empty stream alone does not prove an empty constraint set.</summary>
    internal sealed class Inventory
    {
        private readonly IReadOnlyDictionary<string, Expected> _expected;

        private readonly Dictionary<string, int> _positions;

        public Inventory(
            IReadOnlyDictionary<string, Expected> expected
        )
        {
            _expected = expected;
            _positions = new Dictionary<string, int>(StringComparer.Ordinal);
        }

        internal bool Complete => _expected.All(pair => pair.Value.Dependent.Count == pair.Value.Principal.Count
            && _positions.GetValueOrDefault(pair.Key) == pair.Value.Dependent.Count);

        internal Agreement Observe(
            Row row
        )
        {
            if (!_expected.TryGetValue(row.Name, out var foreign))
            {
                return Agreement.UnknownConstraint;
            }

            var position = _positions.GetValueOrDefault(row.Name);

            if (position >= foreign.Dependent.Count
                || position >= foreign.Principal.Count
                || row.Position != position + 1
                || row.Column != foreign.Dependent[position]
                || row.PrincipalSchema != foreign.Schema
                || row.PrincipalTable != foreign.Table
                || row.PrincipalColumn != foreign.Principal[position]
                || Rule(row.UpdateRule) is not "RESTRICT"
                || Rule(row.DeleteRule) != foreign.Delete
                || row.MatchOption is not "NONE")
            {
                return Agreement.DifferentTuple;
            }

            _positions[row.Name] = position + 1;

            return Agreement.Accepted;
        }
    }
}
