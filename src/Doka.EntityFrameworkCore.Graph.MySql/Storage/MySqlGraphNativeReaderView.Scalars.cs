namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphNativeReaderView
{
    public override bool GetBoolean(
        int ordinal
    )
    {
        try
        {
            return _native.GetBoolean(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override byte GetByte(
        int ordinal
    )
    {
        try
        {
            return _native.GetByte(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override char GetChar(
        int ordinal
    )
    {
        try
        {
            return _native.GetChar(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override DateTime GetDateTime(
        int ordinal
    )
    {
        try
        {
            return _native.GetDateTime(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override decimal GetDecimal(
        int ordinal
    )
    {
        try
        {
            return _native.GetDecimal(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override double GetDouble(
        int ordinal
    )
    {
        try
        {
            return _native.GetDouble(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override float GetFloat(
        int ordinal
    )
    {
        try
        {
            return _native.GetFloat(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override Guid GetGuid(
        int ordinal
    )
    {
        try
        {
            return _native.GetGuid(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override short GetInt16(
        int ordinal
    )
    {
        try
        {
            return _native.GetInt16(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override int GetInt32(
        int ordinal
    )
    {
        try
        {
            return _native.GetInt32(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override long GetInt64(
        int ordinal
    )
    {
        try
        {
            return _native.GetInt64(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override string GetString(
        int ordinal
    )
    {
        try
        {
            return _native.GetString(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }
}
