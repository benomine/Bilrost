using System.Text;

using Bilrost.Excel;
using Bilrost.FixedWidth;

namespace Bilrost.Mapping.Tests;

/// <summary>
/// Tests for the delegates emitted by the fixed-width and Excel generators: the column layout,
/// the line mapper and writer, and the reader factories.
/// </summary>
public sealed class GeneratedFormatTests
{
    [Test]
    public async Task Fixed_width_columns_are_laid_out_from_the_declared_widths()
    {
        var columns = MappedPerson.FixedWidthColumns;

        await Assert.That(columns.Count).IsEqualTo(3);
        await Assert.That(columns[0].Start).IsEqualTo(0);
        await Assert.That(columns[0].Length).IsEqualTo(4);
        await Assert.That(columns[1].Start).IsEqualTo(4);
        await Assert.That(columns[1].Length).IsEqualTo(20);
        await Assert.That(columns[2].Start).IsEqualTo(24);
        await Assert.That(columns[2].Length).IsEqualTo(10);
        await Assert.That(columns.TotalWidth).IsEqualTo(34);
    }

    [Test]
    public async Task Fixed_width_reader_maps_the_columns_and_the_format()
    {
        using var reader = MappedPerson.NewFixedWidthReader(Fixed("7".PadRight(4) + "Ada".PadRight(20) + "27/12/1892\n"));

        MappedPerson? person = await reader.ReadAsync(CancellationToken.None);

        await Assert.That(person).IsNotNull();
        await Assert.That(person!.Id).IsEqualTo(7);
        await Assert.That(person!.Name).IsEqualTo("Ada");
        await Assert.That(person!.DateOfBirth).IsEqualTo(new DateOnly(1892, 12, 27));
    }

    [Test]
    public async Task Fixed_width_writer_renders_the_declared_layout()
    {
        using var stream = new MemoryStream();

        using (var writer = MappedPerson.NewFixedWidthWriter(stream))
        {
            await writer.WriteAsync(new MappedPerson[]
            {
                new MappedPerson { Id = 7, Name = "Ada", DateOfBirth = new DateOnly(1892, 12, 27) },
            }, CancellationToken.None);
        }

        var text = new UTF8Encoding(false).GetString(stream.ToArray());

        await Assert.That(text).IsEqualTo("7".PadRight(4) + "Ada".PadRight(20) + "27/12/1892\n");
    }

    [Test]
    public async Task Excel_reader_maps_the_cells_named_by_the_attributes()
    {
        using var source = new MemoryStream();

        await using (var writer = new MiniExcelItemWriter<MappedAccount>(source, "people"))
        {
            await writer.WriteAsync(new MappedAccount[]
            {
                new MappedAccount { Id = 7, Name = "Ada" },
            }, CancellationToken.None);
        }

        // The writer owns the stream, so the bytes are captured before the sheet is read back.
        await using var reader = MappedAccount.NewExcelReader(new MemoryStream(source.ToArray()), "people");

        MappedAccount? account = await reader.ReadAsync(CancellationToken.None);

        await Assert.That(account).IsNotNull();
        await Assert.That(account!.Id).IsEqualTo(7);
        await Assert.That(account!.Name).IsEqualTo("Ada");
    }

    [Test]
    public async Task Typed_field_attributes_are_laid_out_by_the_fixed_width_generator()
    {
        var columns = MappedMeasure.FixedWidthColumns;

        await Assert.That(columns.Count).IsEqualTo(2);
        await Assert.That(columns[0].Start).IsEqualTo(0);
        await Assert.That(columns[0].Length).IsEqualTo(8);
        await Assert.That(columns[1].Start).IsEqualTo(8);
        await Assert.That(columns[1].Length).IsEqualTo(36);
        await Assert.That(columns.TotalWidth).IsEqualTo(44);
    }

    [Test]
    public async Task Typed_field_attributes_round_trip_through_the_fixed_width_writer()
    {
        var key = Guid.Parse("6b2a6b2a-6b2a-6b2a-6b2a-6b2a6b2a6b2a");
        using var stream = new MemoryStream();

        using (var writer = MappedMeasure.NewFixedWidthWriter(stream))
        {
            await writer.WriteAsync(new MappedMeasure[]
            {
                new MappedMeasure { Total = 1234.56m, Key = key },
            }, CancellationToken.None);
        }

        using var reader = MappedMeasure.NewFixedWidthReader(new MemoryStream(stream.ToArray()));

        MappedMeasure? measure = await reader.ReadAsync(CancellationToken.None);

        await Assert.That(measure).IsNotNull();
        await Assert.That(measure!.Total).IsEqualTo(1234.56m);
        await Assert.That(measure!.Key).IsEqualTo(key);
    }

    private static MemoryStream Fixed(string content) => new(Encoding.UTF8.GetBytes(content));
}
