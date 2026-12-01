namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeRuntimeFactsOriginTests
{
    private sealed class ParameterMutation : DbCommandInterceptor
    {
        private readonly string _facet;
        private readonly string _stage;

        public ParameterMutation(
            string stage,
            string facet
        )
        {
            _stage = stage;
            _facet = facet;
        }

        internal int Calls { get; private set; }
        internal bool NativeCommand { get; private set; }
        internal object? Before { get; private set; }
        internal object? After { get; private set; }
        internal int Executed { get; private set; }

        public override DbCommand CommandInitialized(
            CommandEndEventData eventData,
            DbCommand result
        )
        {
            if (_stage == "initialized"
                && result.CommandText == CatalogSql)
            {
                Mutate(result);
            }

            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (_stage == "executing"
                && command.CommandText == CatalogSql)
            {
                Mutate(command);
            }

            return ValueTask.FromResult(result);
        }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText == CatalogSql)
            {
                Executed++;
            }

            return ValueTask.FromResult(result);
        }

        private void Mutate(
            DbCommand command
        )
        {
            Calls++;
            NativeCommand = command is MySqlCommand;
            var parameter = command.Parameters[0] as MySqlParameter
                ?? throw new InvalidOperationException("The actual catalog parameter is not native.");

            Before = ReadFacet(command, parameter);

            switch (_facet)
            {
                case "count":
                    command.Parameters.Add(new MySqlParameter("@unexpected", "extra"));
                    break;
                case "name":
                    parameter.ParameterName = "@redirectedCatalogTable";
                    break;
                case "db-type":
                    parameter.DbType = parameter.DbType == DbType.Int64
                        ? DbType.String
                        : DbType.Int64;

                    break;
                case "native-type":
                    parameter.MySqlDbType = parameter.MySqlDbType == MySqlDbType.String
                        ? MySqlDbType.VarChar
                        : MySqlDbType.String;

                    break;
                case "direction":
                    parameter.Direction = ParameterDirection.InputOutput;
                    break;
                case "size":
                    parameter.Size = parameter.Size == 0
                        ? 1
                        : 0;

                    break;
                case "precision":
                    parameter.Precision = parameter.Precision == 0
                        ? (byte)1
                        : (byte)0;

                    break;
                case "scale":
                    parameter.Scale = parameter.Scale == 0
                        ? (byte)1
                        : (byte)0;

                    break;
                case "nullability":
                    parameter.IsNullable = !parameter.IsNullable;
                    break;
                default:
                    throw new InvalidOperationException("The actual parameter facet profile is absent.");
            }

            After = ReadFacet(command, parameter);
        }

        private object ReadFacet(
            DbCommand command,
            MySqlParameter parameter
        ) => _facet switch
        {
            "count" => command.Parameters.Count,
            "name" => parameter.ParameterName,
            "db-type" => parameter.DbType,
            "native-type" => parameter.MySqlDbType,
            "direction" => parameter.Direction,
            "size" => parameter.Size,
            "precision" => parameter.Precision,
            "scale" => parameter.Scale,
            "nullability" => parameter.IsNullable,
            _ => throw new InvalidOperationException("The actual parameter facet profile is absent."),
        };
    }
}
