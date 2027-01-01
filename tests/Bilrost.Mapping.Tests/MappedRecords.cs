namespace Bilrost.Mapping.Tests;

using Bilrost.Mapping;

/// <summary>A record mapped by the [Field] attributes; partial so the generators can add the delegates.</summary>
public partial record MappedPerson
{
    [Field("id", Index = 0, Column = "id", Width = 4)]
    public int Id { get; init; }

    [Field("name", Index = 1, Width = 20)]
    public string Name { get; init; } = string.Empty;

    [Field("date_of_birth", Index = 2, Column = "dob", Format = "dd/MM/yyyy", Width = 10)]
    public DateOnly DateOfBirth { get; init; }
}

/// <summary>A record struct mapped by the [Field] attributes.</summary>
public partial record struct MappedTag
{
    [Field("key", Index = 0, Width = 8)]
    public string Key { get; init; }

    [Field("level", Index = 1, Width = 4)]
    public int Level { get; init; }
}

/// <summary>A record whose [Field] names match its properties, so MiniExcel headers line up.</summary>
public partial record MappedAccount
{
    [Field("Id", Index = 0, Width = 6)]
    public int Id { get; init; }

    [Field("Name", Index = 1, Width = 12)]
    public string Name { get; init; } = string.Empty;
}
