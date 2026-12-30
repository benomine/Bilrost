using System.Text;

using Bifrost.FixedWidth;

namespace Bifrost.FixedWidth.Tests;

/// <summary>
/// FixedWidth module tests: splitting a line into columns (trimming padding), skipping a
/// header, resuming from the physical cursor, writing padded columns, zero-padding,
/// writing the header once, and column-set construction guards.
/// </summary>
public class FixedWidthTests
{
    record Row(int Id, string Name);

    /// <summary>Columns: a 4-character ID, a 6-character name, and a total width of 10.</summary>
    static FixedWidthColumnSet Columns() => new(new FixedWidthColumn[]
    {
        new FixedWidthColumn(0, 4),
        new FixedWidthColumn(4, 6),
    });

    [Test]
    public async Task Reader_Slices_Columns_And_Trims_Padding()
    {
        using var reader = new FixedWidthItemReader<Row>(
            Flat("id   name   \n1   alice   \n2   bob     \n"),
            Columns(),
            new Func<FixedWidthLine, Row>(line => new Row(int.Parse(line.GetField(0)), line.GetString(1))),
            new FixedWidthReaderOptions { FixedLineWidth = 12, SkipLines = 1 });

        Row? first = await reader.ReadAsync(CancellationToken.None);
        Row? second = await reader.ReadAsync(CancellationToken.None);
        Row? end = await reader.ReadAsync(CancellationToken.None);

        await Assert.That(first!.Id).IsEqualTo(1);
        await Assert.That(first!.Name).IsEqualTo("alice");
        await Assert.That(second!.Id).IsEqualTo(2);
        await Assert.That(second!.Name).IsEqualTo("bob");
        await Assert.That(end).IsNull();
        await Assert.That(reader.Lines).IsEqualTo(3);
    }

    [Test]
    public async Task Reader_Saves_And_Restores_The_Physical_Cursor()
    {
        const string Source = "id   name   \n1   alice   \n2   bob     \n";
        ExecutionContext context = new();

        using (var reader = new FixedWidthItemReader<Row>(
            Flat(Source),
            Columns(),
            new Func<FixedWidthLine, Row>(line => new Row(int.Parse(line.GetField(0)), line.GetString(1))),
            new FixedWidthReaderOptions { FixedLineWidth = 12, SkipLines = 1 }))
        {
            Row? first = await reader.ReadAsync(CancellationToken.None);
            await Assert.That(first!.Id).IsEqualTo(1);
            reader.Save(context);
        }

        // The cursor stores the number of physical lines consumed, including the header.
        await Assert.That(context.GetAsLong(FixedWidthItemReader<Row>.CursorKey)).IsEqualTo(2);

        using var resumed = new FixedWidthItemReader<Row>(
            Flat(Source),
            Columns(),
            new Func<FixedWidthLine, Row>(line => new Row(int.Parse(line.GetField(0)), line.GetString(1))),
            new FixedWidthReaderOptions { FixedLineWidth = 12 });
        resumed.Restore(context);

        Row? second = await resumed.ReadAsync(CancellationToken.None);
        await Assert.That(second!.Id).IsEqualTo(2);
        await Assert.That(resumed.Lines).IsEqualTo(3);
    }

    [Test]
    public async Task Reader_Raw_Span_Variant_Sees_The_Whole_Line()
    {
        using var reader = new FixedWidthItemReader<string>(
            Flat("1   alice   \n2   bob     \n"),
            Columns(),
            new FixedWidthLineMapper<string>(line => line.ToString()),
            new FixedWidthReaderOptions { FixedLineWidth = 12 });

        string? first = await reader.ReadAsync(CancellationToken.None);

        await Assert.That(first).IsEqualTo("1   alice   ");
    }

    [Test]
    public async Task Writer_Pads_Columns_Writes_Header_Once_And_Drops_Trailing_Padding()
    {
        MemoryStream output = new();

        using (var writer = new FixedWidthItemWriter<Row>(
            output,
            Columns(),
            new FixedWidthLineWriter<Row>((Span<char> line, Row item) =>
            {
                item.Id.TryFormat(line, out int written, default, System.Globalization.CultureInfo.InvariantCulture);
                item.Name.AsSpan().CopyTo(line.Slice(4));
            }),
            new FixedWidthWriterOptions { Header = "id   name" }))
        {
            await writer.WriteAsync(new Row[] { new(1, "alice") }.AsMemory(), CancellationToken.None);
            await writer.WriteAsync(new Row[] { new(2, "bob") }.AsMemory(), CancellationToken.None);
        }

        string text = Encoding.UTF8.GetString(output.ToArray());
        // The header is written only once; trailing padding is trimmed.
        await Assert.That(text).IsEqualTo("id   name\n1   alice\n2   bob\n");
    }

    [Test]
    public async Task Writer_Zero_Pads_A_Column_And_Keeps_A_Custom_New_Line()
    {
        FixedWidthColumnSet padded = new(new FixedWidthColumn[]
        {
            new FixedWidthColumn(0, 4, padWithZeros: true),
            new FixedWidthColumn(4, 6),
        });

        MemoryStream output = new();

        using (var writer = new FixedWidthItemWriter<Row>(
            output,
            padded,
            new FixedWidthLineWriter<Row>((Span<char> line, Row item) =>
            {
                item.Id.TryFormat(line.Slice(3), out int written, default, System.Globalization.CultureInfo.InvariantCulture);
                item.Name.AsSpan().CopyTo(line.Slice(4));
            }),
            new FixedWidthWriterOptions { NewLine = "\r\n" }))
        {
            await writer.WriteAsync(new Row[] { new(7, "alice") }.AsMemory(), CancellationToken.None);
        }

        string text = Encoding.UTF8.GetString(output.ToArray());
        await Assert.That(text).IsEqualTo("0007alice\r\n");
    }

    [Test]
    public void Column_Set_Rejects_Empty_Overlapping_And_Invalid_Columns()
    {
        AssertThrows<ArgumentException>(() => new FixedWidthColumnSet(new FixedWidthColumn[] { }));
        AssertThrows<ArgumentException>(() => new FixedWidthColumnSet(new FixedWidthColumn[]
        {
            new FixedWidthColumn(0, 4),
            new FixedWidthColumn(3, 4),
        }));
        AssertThrows<ArgumentOutOfRangeException>(() => new FixedWidthColumn(-1, 4));
        AssertThrows<ArgumentOutOfRangeException>(() => new FixedWidthColumn(0, 0));
    }

    [Test]
    public void Reader_Requires_A_Buffer_Wider_Than_The_Record()
    {
        Func<FixedWidthLine, Row> map = new Func<FixedWidthLine, Row>(line => new Row(0, line.GetString(0)));

        AssertThrows<ArgumentNullException>(() => new FixedWidthItemReader<Row>(null!, Columns(), map));
        AssertThrows<ArgumentNullException>(() => new FixedWidthItemReader<Row>(Flat("x"), null!, map));
        AssertThrows<ArgumentNullException>(() => new FixedWidthItemReader<Row>(Flat("x"), Columns(), (Func<FixedWidthLine, Row>)null!));
        AssertThrows<ArgumentException>(() => new FixedWidthItemReader<Row>(
            Flat("x"),
            Columns(),
            map,
            new FixedWidthReaderOptions { BufferSize = 10, FixedLineWidth = 12 }));
        AssertThrows<ArgumentException>(() => new FixedWidthItemReader<Row>(
            Flat("x"),
            Columns(),
            map,
            new FixedWidthReaderOptions { BufferSize = 0 }));
    }

    [Test]
    public void Writer_Requires_Stream_Columns_And_Action()
    {
        FixedWidthLineWriter<Row> action = (Span<char> line, Row item) => line[0] = 'x';
        AssertThrows<ArgumentNullException>(() => new FixedWidthItemWriter<Row>(null!, Columns(), action));
        AssertThrows<ArgumentNullException>(() => new FixedWidthItemWriter<Row>(new MemoryStream(), null!, action));
        AssertThrows<ArgumentNullException>(() => new FixedWidthItemWriter<Row>(new MemoryStream(), Columns(), null!));
    }

    static MemoryStream Flat(string content) => new(Encoding.UTF8.GetBytes(content));

    /// <summary>Guard helper: this test suite does not use TUnit's Throws API.</summary>
    static void AssertThrows<TException>(Action action) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }

        Assert.Fail($"Attendu {typeof(TException).Name}, aucune exception levée.");
    }
}