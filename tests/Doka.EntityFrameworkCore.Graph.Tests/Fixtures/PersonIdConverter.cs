namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class PersonIdConverter : ValueConverter<PersonId, Guid>
{
    public PersonIdConverter() : base(value => value.Value, value => new PersonId(value)) { }
}
