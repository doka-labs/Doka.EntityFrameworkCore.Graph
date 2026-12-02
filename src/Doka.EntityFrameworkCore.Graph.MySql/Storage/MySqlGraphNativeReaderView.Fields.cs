namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphNativeReaderView
{
    public override long GetBytes(
        int ordinal,
        long offset,
        byte[]? buffer,
        int index,
        int length
    )
    {
        try
        {
            return _native.GetBytes(ordinal, offset, buffer, index, length);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override long GetChars(
        int ordinal,
        long offset,
        char[]? buffer,
        int index,
        int length
    )
    {
        try
        {
            return _native.GetChars(ordinal, offset, buffer, index, length);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override string GetDataTypeName(
        int ordinal
    )
    {
        try
        {
            return _native.GetDataTypeName(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override IEnumerator GetEnumerator()
    {
        try
        {
            return _native
                .GetEnumerator();
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override Type GetFieldType(
        int ordinal
    )
    {
        try
        {
            return _native.GetFieldType(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override T GetFieldValue<T>(
        int ordinal
    )
    {
        try
        {
            return _native.GetFieldValue<T>(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override async Task<T> GetFieldValueAsync<T>(
        int ordinal,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await _native
                .GetFieldValueAsync<T>(ordinal, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override string GetName(
        int ordinal
    )
    {
        try
        {
            return _native.GetName(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override int GetOrdinal(
        string name
    )
    {
        try
        {
            return _native.GetOrdinal(name);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override object GetValue(
        int ordinal
    )
    {
        try
        {
            return _native.GetValue(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override int GetValues(
        object[] values
    )
    {
        try
        {
            return _native.GetValues(values);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override Type GetProviderSpecificFieldType(
        int ordinal
    )
    {
        try
        {
            return _native.GetProviderSpecificFieldType(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override object GetProviderSpecificValue(
        int ordinal
    )
    {
        try
        {
            return _native.GetProviderSpecificValue(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override int GetProviderSpecificValues(
        object[] values
    )
    {
        try
        {
            return _native.GetProviderSpecificValues(values);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override DataTable? GetSchemaTable()
    {
        try
        {
            return _native.GetSchemaTable();
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override Stream GetStream(
        int ordinal
    )
    {
        try
        {
            return _native.GetStream(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override TextReader GetTextReader(
        int ordinal
    )
    {
        try
        {
            return _native.GetTextReader(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override bool IsDBNull(
        int ordinal
    )
    {
        try
        {
            return _native.IsDBNull(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override async Task<bool> IsDBNullAsync(
        int ordinal,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await _native
                .IsDBNullAsync(ordinal, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }
}
