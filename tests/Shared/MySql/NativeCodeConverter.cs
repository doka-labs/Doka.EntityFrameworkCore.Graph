namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Converts the actual mapped value object in ordinary and generated models.</summary>
public sealed class NativeCodeConverter : ValueConverter<NativeCode, string>
{
    /// <summary>Creates the declarative native converter.</summary>
    public NativeCodeConverter() : base(value => value.Value, value => new NativeCode(value)) { }
}
