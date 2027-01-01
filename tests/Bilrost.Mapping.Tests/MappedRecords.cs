namespace Bilrost.Mapping.Tests;

using Bilrost.Mapping;

/// <summary>A record mapped by the [Field] attributes; partial so the generators can add the delegates.</summary>
public partial record MappedPerson
{
    [Field("id", Index = 0, Column = "id")]
    public int Id { get; init; }

    [Field("name", Index = 1)]
    public string Name { get; init; } = string.Empty;

    [Field("date_of_birth", Index = 2, Column = "dob", Format = "dd/MM/yyyy")]
    public DateOnly DateOfBirth { get; init; }
}

/// <summary>A record struct mapped by the [Field] attributes.</summary>
public partial record struct MappedTag
{
    [Field("key", Index = 0)]
    public string Key { get; init; }

    [Field("level", Index = 1)]
    public int Level { get; init; }
}
