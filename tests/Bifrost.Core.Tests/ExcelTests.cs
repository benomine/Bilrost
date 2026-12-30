using System;

using Bifrost;

using Bifrost.Excel;

using TUnit.Core;

namespace Bifrost.Core.Tests;

/// <summary>
/// Tests du module Excel : écriture d'une feuille (en-tête une seule fois, chunks appendus),
/// lecture en flux par dictionnaire de ligne, saut de lignes, absence de titre, reprise par
/// curseur de ligne, et gardes de construction.
/// </summary>
public class ExcelTests
{
    record Row(int Id, string Name);

    /// <summary>Mappage d'une ligne titrée (MiniExcel renvoie les nombres en double).</summary>
    static Row ToRow(IDictionary<string, object?> row) =>
        new(Convert.ToInt32(row["Id"]), row["Name"]?.ToString() ?? string.Empty);

    /// <summary>Mappage d'une ligne sans titre : les colonnes sont indexées par lettre.</summary>
    static Row ToColumnRow(IDictionary<string, object?> row) =>
        new(Convert.ToInt32(row["A"]), row["B"]?.ToString() ?? string.Empty);

    /// <summary>
    /// Écrit les chunks dans une feuille et rend les octets xlsx : le writer dispose le flux,
    /// donc les octets sont capturés avant la sortie du bloc using.
    /// </summary>
    static async Task<byte[]> WriteBytes(params Row[][] chunks)
    {
        MemoryStream output = new();
        await using (var writer = new MiniExcelItemWriter<Row>(output, "Bifrost", new MiniExcelWriterOptions { Overwrite = true }))
        {
            foreach (Row[] chunk in chunks)
            {
                await writer.WriteAsync(chunk.AsMemory(), CancellationToken.None);
            }

            return output.ToArray();
        }
    }

    [Test]
    public async Task Writer_Then_Reader_Round_Trip_The_Sheet()
    {
        byte[] bytes = await WriteBytes(
            new Row[] { new(1, "alice"), new(2, "bob") },
            new Row[] { new(3, "carol") });

        await Assert.That(bytes.Length).IsGreaterThan(0);

        await using var reader = new MiniExcelItemReader<Row>(
            new MemoryStream(bytes),
            "Bifrost",
            new Func<IDictionary<string, object?>, Row>(ToRow));

        Row? first = await reader.ReadAsync(CancellationToken.None);
        Row? second = await reader.ReadAsync(CancellationToken.None);
        Row? third = await reader.ReadAsync(CancellationToken.None);
        Row? end = await reader.ReadAsync(CancellationToken.None);

        await Assert.That(first!.Id).IsEqualTo(1);
        await Assert.That(first!.Name).IsEqualTo("alice");
        await Assert.That(second!.Id).IsEqualTo(2);
        await Assert.That(third!.Id).IsEqualTo(3);
        await Assert.That(third!.Name).IsEqualTo("carol");
        await Assert.That(end).IsNull();
        await Assert.That(reader.RowsRead).IsEqualTo(3);
    }

    [Test]
    public async Task Reader_SkipRows_Skips_Data_Rows()
    {
        byte[] bytes = await WriteBytes(new Row[] { new(1, "alice"), new(2, "bob"), new(3, "carol") });

        await using var reader = new MiniExcelItemReader<Row>(
            new MemoryStream(bytes),
            "Bifrost",
            new Func<IDictionary<string, object?>, Row>(ToRow),
            new MiniExcelReaderOptions { SkipRows = 1 });

        Row? first = await reader.ReadAsync(CancellationToken.None);

        await Assert.That(first!.Id).IsEqualTo(2);
        await Assert.That(reader.RowsRead).IsEqualTo(2);
    }

    [Test]
    public async Task Reader_Without_Title_Keys_Columns_By_Letter()
    {
        MemoryStream output = new();

        await using (var writer = new MiniExcelItemWriter<Row>(output, "Bifrost", new MiniExcelWriterOptions { WriteHeader = false }))
        {
            await writer.WriteAsync(new Row[] { new(1, "alice") }.AsMemory(), CancellationToken.None);
            byte[] bytes = output.ToArray();

            await using var reader = new MiniExcelItemReader<Row>(
                new MemoryStream(bytes),
                "Bifrost",
                new Func<IDictionary<string, object?>, Row>(ToColumnRow),
                new MiniExcelReaderOptions { HasTitle = false });

            Row? first = await reader.ReadAsync(CancellationToken.None);

            await Assert.That(first!.Id).IsEqualTo(1);
            await Assert.That(first!.Name).IsEqualTo("alice");
        }
    }

    [Test]
    public async Task Reader_Saves_And_Restores_The_Row_Cursor()
    {
        byte[] bytes = await WriteBytes(new Row[] { new(1, "alice"), new(2, "bob"), new(3, "carol") });
        ExecutionContext context = new();

        await using (var reader = new MiniExcelItemReader<Row>(
            new MemoryStream(bytes),
            "Bifrost",
            new Func<IDictionary<string, object?>, Row>(ToRow)))
        {
            Row? first = await reader.ReadAsync(CancellationToken.None);
            await Assert.That(first!.Id).IsEqualTo(1);
            reader.Save(context);
        }

        await Assert.That(context.GetAsLong(MiniExcelItemReader<Row>.RowCursorKey)).IsEqualTo(1);

        await using var resumed = new MiniExcelItemReader<Row>(
            new MemoryStream(bytes),
            "Bifrost",
            new Func<IDictionary<string, object?>, Row>(ToRow));
        resumed.Restore(context);

        Row? second = await resumed.ReadAsync(CancellationToken.None);
        await Assert.That(second!.Id).IsEqualTo(2);
        await Assert.That(resumed.RowsRead).IsEqualTo(2);
    }

    [Test]
    public async Task Writer_Appends_Chunks_And_Skips_The_Empty_One()
    {
        byte[] bytes = await WriteBytes(
            new Row[] { new(1, "alice") },
            new Row[0],
            new Row[] { new(2, "bob") });

        await using var reader = new MiniExcelItemReader<Row>(
            new MemoryStream(bytes),
            "Bifrost",
            new Func<IDictionary<string, object?>, Row>(ToRow));

        Row? first = await reader.ReadAsync(CancellationToken.None);
        Row? second = await reader.ReadAsync(CancellationToken.None);
        Row? end = await reader.ReadAsync(CancellationToken.None);

        await Assert.That(first!.Id).IsEqualTo(1);
        await Assert.That(second!.Id).IsEqualTo(2);
        await Assert.That(end).IsNull();
    }

    [Test]
    public async Task Writer_Empty_Chunk_Writes_Nothing()
    {
        MemoryStream output = new();
        await using var writer = new MiniExcelItemWriter<Row>(output, "Bifrost");

        await writer.WriteAsync(ReadOnlyMemory<Row>.Empty, CancellationToken.None);

        await Assert.That(output.Length).IsEqualTo(0);
    }

    [Test]
    public Task Reader_Requires_Stream_And_Mapper()
    {
        Func<IDictionary<string, object?>, Row> map = new Func<IDictionary<string, object?>, Row>(ToRow);

        AssertThrows<ArgumentNullException>(() => new MiniExcelItemReader<Row>(null!, "Bifrost", map));
        AssertThrows<ArgumentNullException>(() => new MiniExcelItemReader<Row>(new MemoryStream(), "Bifrost", null!));
        // Le nom de feuille n'est pas validé à la construction : null et "" désignent la première feuille.
        _ = new MiniExcelItemReader<Row>(new MemoryStream(), null!, map);
        return Task.CompletedTask;
    }

    [Test]
    public async Task Writer_Rejects_An_Empty_Sheet_Name()
    {
        MemoryStream output = new();
        await using var writer = new MiniExcelItemWriter<Row>(output, "");

        AssertThrows<ArgumentException>(() => writer.WriteAsync(new Row[] { new(1, "alice") }.AsMemory(), CancellationToken.None).AsTask().GetAwaiter().GetResult());
    }

    [Test]
    public Task Writer_Requires_A_Stream()
    {
        AssertThrows<ArgumentNullException>(() => new MiniExcelItemWriter<Row>(null!, "Bifrost"));
        return Task.CompletedTask;
    }

    [Test]
    public async Task Reader_Sync_Dispose_Closes_The_Enumerator_And_The_Stream()
    {
        byte[] bytes = await WriteBytes(new Row[] { new(1, "alice"), new(2, "bob") });
        MemoryStream source = new(bytes);
        var reader = new MiniExcelItemReader<Row>(source, "Bifrost", new Func<IDictionary<string, object?>, Row>(ToRow));

        Row? first = await reader.ReadAsync(CancellationToken.None);
        await Assert.That(first!.Id).IsEqualTo(1);

        reader.Dispose();
        // Le second appel est un no-op : la garde _disposed protège la double fermeture.
        reader.Dispose();

        // Un reader fermé refuse de lire : l'énumérateur est clos.
        AssertThrows<ObjectDisposedException>(
            () => reader.ReadAsync(CancellationToken.None).AsTask().GetAwaiter().GetResult());
        AssertThrows<ObjectDisposedException>(() => source.ReadByte());
    }

    [Test]
    public async Task Reader_Restarts_The_Seekable_Stream_On_Restore()
    {
        byte[] bytes = await WriteBytes(new Row[] { new(1, "alice"), new(2, "bob"), new(3, "carol") });
        ExecutionContext context = new();

        await using var reader = new MiniExcelItemReader<Row>(
            new MemoryStream(bytes),
            "Bifrost",
            new Func<IDictionary<string, object?>, Row>(ToRow));

        Row? first = await reader.ReadAsync(CancellationToken.None);
        await Assert.That(first!.Id).IsEqualTo(1);
        reader.Save(context);
        await Assert.That(reader.RowsRead).IsEqualTo(1);

        // Restore rembobine le flux et rejoue les lignes titrées jusqu'au curseur sans mapper.
        reader.Restore(context);

        Row? second = await reader.ReadAsync(CancellationToken.None);
        await Assert.That(second!.Id).IsEqualTo(2);
        await Assert.That(reader.RowsRead).IsEqualTo(2);
    }

    [Test]
    public async Task Writer_Sync_Dispose_Writes_The_Sheet_And_Is_Idempotent()
    {
        OpenStream target = new();
        var writer = new MiniExcelItemWriter<Row>(target, "Bifrost", new MiniExcelWriterOptions { Overwrite = true });

        await writer.WriteAsync(new Row[] { new(1, "alice"), new(2, "bob") }.AsMemory(), CancellationToken.None);
        writer.Dispose();
        writer.Dispose();

        // Un writer fermé refuse d'écrire : la feuille est finalisée.
        AssertThrows<ObjectDisposedException>(
            () => writer.WriteAsync(new Row[] { new(3, "carol") }.AsMemory(), CancellationToken.None).AsTask().GetAwaiter().GetResult());

        byte[] bytes = target.Inner.ToArray();
        await Assert.That(bytes.Length).IsGreaterThan(0);

        await using var reader = new MiniExcelItemReader<Row>(
            new MemoryStream(bytes),
            "Bifrost",
            new Func<IDictionary<string, object?>, Row>(ToRow));

        Row? first = await reader.ReadAsync(CancellationToken.None);
        Row? second = await reader.ReadAsync(CancellationToken.None);
        Row? end = await reader.ReadAsync(CancellationToken.None);

        await Assert.That(first!.Id).IsEqualTo(1);
        await Assert.That(second!.Id).IsEqualTo(2);
        await Assert.That(end).IsNull();
    }

    /// <summary>Flux qui ignore sa propre fermeture : permet de lire les octets écrits après Dispose.</summary>
    sealed class OpenStream : Stream
    {
        public MemoryStream Inner { get; } = new();

        public override bool CanRead => Inner.CanRead;
        public override bool CanSeek => Inner.CanSeek;
        public override bool CanWrite => Inner.CanWrite;
        public override long Length => Inner.Length;

        public override long Position
        {
            get => Inner.Position;
            set => Inner.Position = value;
        }

        public override void Flush() => Inner.Flush();

        public override int Read(byte[] buffer, int offset, int count) => Inner.Read(buffer, offset, count);

        public override long Seek(long offset, SeekOrigin origin) => Inner.Seek(offset, origin);

        public override void SetLength(long value) => Inner.SetLength(value);

        public override void Write(byte[] buffer, int offset, int count) => Inner.Write(buffer, offset, count);

        protected override void Dispose(bool disposing)
        {
            // Volontaire : le writer ferme le flux, les octets restent lisibles pour l'assertion.
            Inner.Flush();
        }
    }

    /// <summary>Utilitaire de garde : la suite n'utilise pas l'API Throws de TUnit.</summary>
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
