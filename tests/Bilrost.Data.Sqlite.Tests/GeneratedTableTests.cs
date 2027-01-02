using Microsoft.Data.Sqlite;

using Bilrost.Mapping;

namespace Bilrost.Data.Sqlite.Tests;

/// <summary>
/// The SQL statements emitted from [Table], [KeyField], and the typed field attributes,
/// run against a real SQLite file: insert, update, delete, and the generated SELECT.
/// </summary>
public sealed class GeneratedTableTests
{
    [Test]
    public async Task Statements_are_generated_from_the_declared_columns()
    {
        await Assert.That(MappedCustomer.DbTable).IsEqualTo("CUSTOMER");
        await Assert.That(MappedCustomer.DbColumns.Count).IsEqualTo(3);
        await Assert.That(MappedCustomer.InsertSql).IsEqualTo(
            "INSERT INTO CUSTOMER (CUSTOMER_ID, NAME, DOB) VALUES (@CUSTOMER_ID, @NAME, @DOB)");
        await Assert.That(MappedCustomer.UpdateSql).IsEqualTo(
            "UPDATE CUSTOMER SET NAME = @NAME, DOB = @DOB WHERE CUSTOMER_ID = @CUSTOMER_ID");
        await Assert.That(MappedCustomer.DeleteSql).IsEqualTo(
            "DELETE FROM CUSTOMER WHERE CUSTOMER_ID = @CUSTOMER_ID");
        await Assert.That(MappedCustomer.SelectSql).IsEqualTo(
            "SELECT CUSTOMER_ID, NAME, DOB FROM CUSTOMER");
    }

    [Test]
    public async Task Generated_statements_write_and_read_the_table()
    {
        var path = Path.Combine(Path.GetTempPath(), "bilrost-customer-" + Guid.NewGuid().ToString("N") + ".db");
        var connectionString = $"Data Source={path}";

        using (var setup = new SqliteConnection(connectionString))
        {
            setup.Open();

            using var command = setup.CreateCommand();
            command.CommandText = "CREATE TABLE CUSTOMER (CUSTOMER_ID INTEGER NOT NULL PRIMARY KEY, NAME TEXT NOT NULL, DOB TEXT NOT NULL)";
            await command.ExecuteNonQueryAsync(CancellationToken.None);
        }

        using (var insert = MappedCustomer.NewDbInsertWriter(() => new SqliteConnection(connectionString)))
        {
            await insert.WriteAsync(new MappedCustomer[]
            {
                new MappedCustomer { Id = 7, Name = "Ada", DateOfBirth = new DateOnly(1892, 12, 27) },
                new MappedCustomer { Id = 8, Name = "Bob", DateOfBirth = new DateOnly(1900, 1, 1) },
            }, CancellationToken.None);

            await insert.CommitAsync(CancellationToken.None);
            await Assert.That(insert.RowsAffected).IsEqualTo(2);
        }

        using (var update = MappedCustomer.NewDbUpdateWriter(() => new SqliteConnection(connectionString)))
        {
            await update.WriteAsync(new MappedCustomer[]
            {
                new MappedCustomer { Id = 7, Name = "Augusta", DateOfBirth = new DateOnly(1892, 12, 27) },
            }, CancellationToken.None);

            await update.CommitAsync(CancellationToken.None);
            await Assert.That(update.RowsAffected).IsEqualTo(1);
        }

        using (var delete = MappedCustomer.NewDbDeleteWriter(() => new SqliteConnection(connectionString)))
        {
            await delete.WriteAsync(new MappedCustomer[]
            {
                new MappedCustomer { Id = 8, Name = "Bob", DateOfBirth = new DateOnly(1900, 1, 1) },
            }, CancellationToken.None);

            await delete.CommitAsync(CancellationToken.None);
            await Assert.That(delete.RowsAffected).IsEqualTo(1);
        }

        using var read = new SqliteConnection(connectionString);
        read.Open();

        using var scanner = new SqliteCommand(MappedCustomer.SelectSql, read);
        using var rows = await scanner.ExecuteReaderAsync(CancellationToken.None);

        await Assert.That(await rows.ReadAsync(CancellationToken.None)).IsTrue();
        await Assert.That(rows.GetInt32(0)).IsEqualTo(7);
        await Assert.That(rows.GetString(1)).IsEqualTo("Augusta");
        await Assert.That(rows.GetString(2).Substring(0, 10)).IsEqualTo("1892-12-27");
        await Assert.That(await rows.ReadAsync(CancellationToken.None)).IsFalse();
    }
}

/// <summary>A record whose generated statements target the CUSTOMER table, keyed by [KeyField].</summary>
[Table("CUSTOMER")]
public partial record MappedCustomer
{
    [KeyField("id", Index = 0, Column = "CUSTOMER_ID")]
    public int Id { get; init; }

    [Field("name", Index = 1, Column = "NAME")]
    public string Name { get; init; } = string.Empty;

    [DateField("date_of_birth", Index = 2, Column = "DOB", Format = "dd/MM/yyyy")]
    public DateOnly DateOfBirth { get; init; }
}
