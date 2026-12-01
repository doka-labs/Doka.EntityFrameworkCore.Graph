namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphNativeColumnFacts
{
    internal sealed partial class ComparisonDomain
    {
        private static Profile Classify(
            MySqlGraphMutationScope frame,
            MySqlGraphOwnerImageInput input,
            Column child
        )
        {
            frame.Execution.Retain(1);
            try
            {
                var parameter = input.CreateParameter("comparisonProfile");
                var type = child.DataType.ToLowerInvariant();

                // WHY: Native constant comparison can round a decimal to the child's stored scale.
                // A dictionary field keeps the original fraction and changes which rows match.
                if (parameter.Value is decimal)
                {
                    return Profile.Original;
                }

                if (parameter is
                    {
                        Value: string,
                        MySqlDbType: MySqlDbType.VarChar
                        or MySqlDbType.VarString
                        or MySqlDbType.String
                        or MySqlDbType.TinyText
                        or MySqlDbType.Text
                        or MySqlDbType.MediumText
                        or MySqlDbType.LongText,
                    }
                    && type is "char" or "varchar" or "tinytext" or "text" or "mediumtext" or "longtext"
                    && StringComparer.OrdinalIgnoreCase.Equals(child.CharacterSet, "utf8mb4")
                    && child.Collation is not null)
                {
                    return Profile.Text;
                }

                if (parameter is
                    {
                        Value: byte[],
                        MySqlDbType: MySqlDbType.Binary
                        or MySqlDbType.VarBinary
                        or MySqlDbType.TinyBlob
                        or MySqlDbType.Blob
                        or MySqlDbType.MediumBlob
                        or MySqlDbType.LongBlob,
                    }
                    && type is "binary" or "varbinary" or "tinyblob" or "blob" or "mediumblob" or "longblob")
                {
                    return Profile.Binary;
                }

                if (type is "tinyint" or "smallint" or "mediumint" or "int" or "bigint" or "decimal"
                    && ExactNumeric(parameter))
                {
                    return Profile.Decimal;
                }

                // WHY: A stored field can change constant comparison context, as the actual YEAR oracle shows.
                return Profile.Original;
            }
            finally
            {
                frame.Execution.Release(1);
            }
        }

        private static bool ExactNumeric(
            MySqlParameter parameter
        ) => (parameter.Value, parameter.MySqlDbType) switch
        {
            (bool, MySqlDbType.Bool)
                or (sbyte, MySqlDbType.Byte)
                or (byte, MySqlDbType.UByte)
                or (short, MySqlDbType.Int16)
                or (ushort, MySqlDbType.UInt16)
                or (int, MySqlDbType.Int24 or MySqlDbType.Int32)
                or (uint, MySqlDbType.UInt24 or MySqlDbType.UInt32)
                or (long, MySqlDbType.Int64)
                or (ulong, MySqlDbType.UInt64)
                or (decimal, MySqlDbType.Decimal or MySqlDbType.NewDecimal) => true,
            _ => false,
        };

        private static string Declaration(
            Profile profile,
            Column child,
            ISqlGenerationHelper helper
        )
        {
            if (profile is Profile.Original)
            {
                return string.Empty;
            }

            var type = profile switch
            {
                Profile.Text => TextDeclaration(child),
                Profile.Binary => "LONGBLOB",
                Profile.Decimal => "DECIMAL(65,30)",

                // WHY: The original comparison profile returned before native declaration selection.
                Profile.Original => throw Invariant("The original comparison profile bypasses native declarations."),
                _ => throw Invariant("The comparison profile has no actual native declaration."),
            };

            return $$"""
                {{helper.DelimitIdentifier("Sequence")}} BIGINT NOT NULL PRIMARY KEY,
                {{helper.DelimitIdentifier("Input")}} {{type}} NULL,UNIQUE KEY
                 {{helper.DelimitIdentifier("InputIdentity")}} ({{helper.DelimitIdentifier("Input")}})
                """;
        }

        private static string TextDeclaration(
            Column child
        )
        {
            RequireDomainIdentifier(child.CharacterSet!);
            RequireDomainIdentifier(child.Collation!);

            return $$"""LONGTEXT CHARACTER SET {{child.CharacterSet}} COLLATE {{child.Collation}}""";
        }
    }
}
