namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Reads original bytes under the driver's qualified fixed- or variable-binary column contract.</summary>
internal static class MySqlGraphNativeBinaryCarrier
{
    /// <summary>Selects metadata inputs without qualifying a native carrier or granting row authority.</summary>
    internal static bool IsCandidate(
        IProperty property
    )
    {
        var mapping = property.GetRelationalTypeMapping();

        return (mapping.Converter?.ProviderClrType ?? mapping.ClrType) == typeof(byte[])
            && MySqlGraphIdentityFacts.ScalarTypeNameBase(mapping) is "binary" or "varbinary"
            && (property.GetMaxLength() ?? mapping.Size) == 16;
    }

    /// <summary>Checks the original result's schema before any row, including empty and all-NULL results.</summary>
    internal static void RequireLayout(
        MySqlGraphMutationScope frame,
        GraphModelDescriptor definition,
        GraphSourceDescriptor source,
        MySqlGraphDirectQuery.Origin origin,
        MySqlGraphNativeColumnFacts.ProtectedColumns columns,
        MySqlDataReader original
    )
    {
        RequireHeader(frame, definition, source, origin, columns, original);
        RequireSchema(origin, original);
    }

    /// <summary>Qualifies the actual stage field without claiming that it is an original source base column.</summary>
    internal static void RequireStageLayout(
        MySqlGraphMutationScope frame,
        MySqlGraphObservedRelation relation,
        MySqlGraphNativeColumnFacts.StageDomains domains,
        MySqlGraphDirectQuery.Origin origin,
        IProperty carrier,
        MySqlDataReader original
    )
    {
        RequireStageHeader(frame, relation, domains, origin, carrier, original);
        RequireSchema(origin, original);
    }

    private static void RequireSchema(
        MySqlGraphDirectQuery.Origin origin,
        MySqlDataReader original
    )
    {
        var schema = original.GetColumnSchema();
        var fieldType = original.GetFieldType(origin.Ordinal);

        // WHY: Header validation already binds the CLR type to the protected physical binary kind.
        // Connector 3 reports only fixed BINARY(16) as Guid; VARBINARY(16) keeps its byte[] schema.
        if (schema.Count != original.FieldCount
            || schema[origin.Ordinal] is not MySqlDbColumn column
            || column.ColumnOrdinal != origin.Ordinal
            || !StringComparer.Ordinal.Equals(column.ColumnName, origin.ExpectedName)
            || column.DataType != fieldType
            || column.ProviderType
            != (fieldType == typeof(Guid)
                ? MySqlDbType.Guid
                : MySqlDbType.VarBinary)
            || column.ColumnSize != 16)
        {
            throw Unqualified("The original binary result has no qualified sixteen-byte native schema.");
        }
    }

    /// <summary>Copies one nonnull original binary value under the already checked native result layout.</summary>
    internal static byte[] Read(
        MySqlGraphMutationScope frame,
        GraphModelDescriptor definition,
        GraphSourceDescriptor source,
        MySqlGraphDirectQuery.Origin origin,
        MySqlGraphNativeColumnFacts.ProtectedColumns columns,
        MySqlDataReader original
    )
    {
        RequireHeader(frame, definition, source, origin, columns, original);

        return ReadBytes(origin, original);
    }

    /// <summary>Copies bytes under the actual published stage's copied-field and native schema qualification.</summary>
    internal static byte[] ReadStage(
        MySqlGraphMutationScope frame,
        MySqlGraphObservedRelation relation,
        MySqlGraphNativeColumnFacts.StageDomains domains,
        MySqlGraphDirectQuery.Origin origin,
        IProperty carrier,
        MySqlDataReader original
    )
    {
        RequireStageHeader(frame, relation, domains, origin, carrier, original);

        return ReadBytes(origin, original);
    }

    private static byte[] ReadBytes(
        MySqlGraphDirectQuery.Origin origin,
        MySqlDataReader original
    ) => ReadProjection(original, origin.Ordinal);

    /// <summary>
    /// Copies only a previously qualified binary scalar; callers retain their distinct row authority.
    /// </summary>
    internal static byte[] ReadProjection(
        DbDataReader original,
        int ordinal
    )
    {
        if (original.IsDBNull(ordinal))
        {
            throw Unqualified("Native NULL provenance must be handled before binary scalar transport.");
        }

        var length = original.GetBytes(ordinal, 0, null, 0, 0);

        if (length is < 0 or > 16)
        {
            throw Unqualified("The native binary value exceeds its qualified bounded carrier.");
        }

        var bytes = new byte[(int)length];

        if (original.GetBytes(ordinal, 0, bytes, 0, bytes.Length) != length)
        {
            throw Unqualified("The original native binary value was not read completely.");
        }

        return bytes;
    }

    private static void RequireStageHeader(
        MySqlGraphMutationScope frame,
        MySqlGraphObservedRelation relation,
        MySqlGraphNativeColumnFacts.StageDomains domains,
        MySqlGraphDirectQuery.Origin origin,
        IProperty carrier,
        MySqlDataReader original
    )
    {
        relation.RequireCurrent(frame, relation.Binding.Descriptor);

        if (!ReferenceEquals(relation.Domains, domains))
        {
            throw Unqualified("The copied binary field belongs to another actual stage witness.");
        }

        var facts = domains.RequireField(
            frame,
            relation.Binding,
            domains.Table,
            relation.Layout,
            origin.Property,
            carrier);

        if (!IsCandidate(origin.Property)
            || origin.Kind is not MySqlGraphDirectQuery.Carrier.Native
            || origin.WireType != typeof(byte[])
            || origin.TransportMapping.ClrType != typeof(byte[])
            || (origin.TransportMapping.Converter?.ProviderClrType ?? origin.TransportMapping.ClrType) != typeof(byte[])
            || facts.DataType is not ("binary" or "varbinary")
            || facts.Length != 16
            || original.IsClosed
            || (uint)origin.Ordinal >= (uint)original.FieldCount
            || !StringComparer.Ordinal.Equals(original.GetName(origin.Ordinal), origin.ExpectedName)
            || original.GetFieldType(origin.Ordinal) != NativeFieldType(facts.DataType))
        {
            throw Unqualified("The copied stage field has no qualified native binary carrier for this source tag.");
        }
    }

    private static void RequireHeader(
        MySqlGraphMutationScope frame,
        GraphModelDescriptor definition,
        GraphSourceDescriptor source,
        MySqlGraphDirectQuery.Origin origin,
        MySqlGraphNativeColumnFacts.ProtectedColumns columns,
        MySqlDataReader original
    )
    {
        var facts = columns.RequireSource(frame, definition, source, origin.Property);

        if (!IsCandidate(origin.Property)
            || origin.Kind is not MySqlGraphDirectQuery.Carrier.Native
            || origin.WireType != typeof(byte[])
            || origin.TransportMapping.ClrType != typeof(byte[])
            || (origin.TransportMapping.Converter?.ProviderClrType ?? origin.TransportMapping.ClrType) != typeof(byte[])
            || facts.DataType is not ("binary" or "varbinary")
            || facts.Length != 16
            || StoreObjectIdentifier.Create(source.Metadata, StoreObjectType.Table) is not { } table
            || origin.Table != table
            || origin.Property.GetColumnName(table) != origin.Column
            || original.IsClosed
            || (uint)origin.Ordinal >= (uint)original.FieldCount
            || !StringComparer.Ordinal.Equals(original.GetName(origin.Ordinal), origin.ExpectedName)
            || original.GetFieldType(origin.Ordinal) != NativeFieldType(facts.DataType))
        {
            throw Unqualified("The source has no protected native binary carrier for this exact origin.");
        }
    }

    /// <summary>Maps a protected physical binary kind to the driver's exact column representation.</summary>
    private static Type NativeFieldType(
        string nativeKind
    ) => nativeKind switch
    {
        "binary" => typeof(Guid),
        "varbinary" => typeof(byte[]),
        _ => throw Unqualified("The protected source does not have a supported native binary kind."),
    };

    private static GraphQueryException Unqualified(
        string message
    ) => new(GraphQueryFailureReason.QualificationUndetermined, message);
}
