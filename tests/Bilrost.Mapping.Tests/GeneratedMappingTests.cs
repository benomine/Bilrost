using System.Data;
using System.Text;

using Microsoft.Data.SqlClient;

namespace Bilrost.Mapping.Tests;

/// <summary>
/// Tests for the delegates emitted by the source generators from the [Field] attributes: the CSV
/// row mapper and reader factory, the provider-neutral parameter factory, the value binder, and the
/// writer factory. No hand-written parsing lambda and no hand-written parameter helper.
/// </summary>
public sealed class GeneratedMappingTests
{
    [Test]
    public async Task Csv_mapper_maps_positions_and_format()
    {
        await using var reader = MappedPerson.NewCsvReader(
            Csv("id,name,date_of_birth\n7,Ada,27/12/1892\n"), new Csv.CsvSpec());

        MappedPerson? person = await reader.ReadAsync(CancellationToken.None);

        await Assert.That(person).IsNotNull();
        await Assert.That(person!.Id).IsEqualTo(7);
        await Assert.That(person!.Name).IsEqualTo("Ada");
        await Assert.That(person!.DateOfBirth).IsEqualTo(new DateOnly(1892, 12, 27));
    }

    [Test]
    public async Task Csv_mapper_maps_a_record_struct()
    {
        await using var reader = MappedTag.NewCsvReader(
            Csv("key,level\nalpha,3\n"), new Csv.CsvSpec());

        MappedTag tag = await reader.ReadAsync(CancellationToken.None);

        await Assert.That(tag.Key).IsEqualTo("alpha");
        await Assert.That(tag.Level).IsEqualTo(3);
    }

    [Test]
    public async Task Parameter_factory_names_and_types_come_from_the_attributes()
    {
        using var connection = new SqlConnection("Data Source=.;");

        var parameters = MappedPerson.DbParameters(connection);

        await Assert.That(parameters.Length).IsEqualTo(3);
        await Assert.That(parameters[0].ParameterName).IsEqualTo("id");
        await Assert.That(parameters[0].DbType).IsEqualTo(DbType.Int32);
        await Assert.That(parameters[1].ParameterName).IsEqualTo("name");
        await Assert.That(parameters[1].DbType).IsEqualTo(DbType.String);
        await Assert.That(parameters[2].ParameterName).IsEqualTo("dob");
        await Assert.That(parameters[2].DbType).IsEqualTo(DbType.Date);
    }

    [Test]
    public async Task Binder_rewrites_the_parameter_values_from_one_record()
    {
        using var connection = new SqlConnection("Data Source=.;");

        var parameters = MappedPerson.DbParameters(connection);
        MappedPerson.DbBinder(new MappedPerson
        {
            Id = 7,
            Name = "Ada",
            DateOfBirth = new DateOnly(1892, 12, 27),
        }, parameters);

        await Assert.That(parameters[0].Value).IsEqualTo(7);
        await Assert.That(parameters[1].Value).IsEqualTo("Ada");
        // DateOnly is stored as a DateTime at midnight, the shape every provider accepts.
        await Assert.That(parameters[2].Value).IsEqualTo(new DateTime(1892, 12, 27));
    }

    [Test]
    public async Task Writer_factory_wires_the_generated_parameters_and_binder()
    {
        using var writer = MappedPerson.NewDbWriter(
            () => new SqlConnection("Data Source=.;"),
            "insert into people (id, name, dob) values (@id, @name, @dob)");

        await Assert.That(writer).IsNotNull();
        await Assert.That(writer.RowsAffected).IsEqualTo(0L);
    }

    private static MemoryStream Csv(string content) => new(Encoding.UTF8.GetBytes(content));
}
