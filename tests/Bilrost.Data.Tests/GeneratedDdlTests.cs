using Bilrost.Mapping;

namespace Bilrost.Data.Tests;

/// <summary>
/// The <c>CREATE TABLE</c> and <c>DROP TABLE</c> statements the dialect builds from the columns a
/// record declares with <c>[Table]</c>, <c>[KeyField]</c>, and the typed field attributes. Each engine
/// types the same record with its own column types, quoting, and idempotent DDL wrapper.
/// </summary>
public sealed class GeneratedDdlTests
{
    [Test]
    public async Task Postgres_types_the_record_with_its_own_column_types()
    {
        var dialect = new Postgres.PostgresSqlDialect("bilrost");

        await Assert.That(GeneratedCustomer.NewDbCreateTableSql(dialect)).IsEqualTo(
            "CREATE TABLE IF NOT EXISTS \"sales\".\"CUSTOMER\" (\"CUSTOMER_ID\" BIGINT, \"NAME\" VARCHAR(30), \"EXT_ID\" UUID, \"DOB\" DATE, \"BALANCE\" NUMERIC, \"ACTIVE\" BOOLEAN, PRIMARY KEY (\"CUSTOMER_ID\"))");
        await Assert.That(GeneratedCustomer.NewDbDropTableSql(dialect)).IsEqualTo(
            "DROP TABLE IF EXISTS \"sales\".\"CUSTOMER\"");
    }

    [Test]
    public async Task SqlServer_types_the_record_with_its_own_column_types()
    {
        var dialect = new SqlServer.SqlServerSqlDialect("bilrost");

        var create = GeneratedCustomer.NewDbCreateTableSql(dialect);
        await Assert.That(create).Contains("IF OBJECT_ID(N'[sales].[CUSTOMER]', N'U') IS NULL");
        await Assert.That(create).Contains("CREATE TABLE [sales].[CUSTOMER] ([CUSTOMER_ID] BIGINT, [NAME] NVARCHAR(30), [EXT_ID] UNIQUEIDENTIFIER, [DOB] DATE, [BALANCE] DECIMAL(18,2), [ACTIVE] BIT, PRIMARY KEY ([CUSTOMER_ID]))");
        await Assert.That(GeneratedCustomer.NewDbDropTableSql(dialect)).IsEqualTo(
            "IF OBJECT_ID(N'[sales].[CUSTOMER]', N'U') IS NOT NULL DROP TABLE [sales].[CUSTOMER]");
    }

    [Test]
    public async Task Sqlite_prefixes_the_schema_and_stores_every_type_as_text()
    {
        var dialect = new Sqlite.SqliteSqlDialect("sales");

        await Assert.That(GeneratedCustomer.NewDbCreateTableSql(dialect)).IsEqualTo(
            "CREATE TABLE IF NOT EXISTS \"sales\".\"CUSTOMER\" (\"CUSTOMER_ID\" INTEGER, \"NAME\" TEXT, \"EXT_ID\" TEXT, \"DOB\" TEXT, \"BALANCE\" NUMERIC, \"ACTIVE\" INTEGER, PRIMARY KEY (\"CUSTOMER_ID\"))");
    }

    [Test]
    public async Task Columns_keep_their_declared_type_width_and_key_flag()
    {
        await Assert.That(GeneratedCustomer.DbSchema).IsEqualTo("sales");
        await Assert.That(GeneratedCustomer.DbTableName).IsEqualTo("CUSTOMER");
        await Assert.That(GeneratedCustomer.DbTableColumns.Count).IsEqualTo(6);
        await Assert.That(GeneratedCustomer.DbTableColumns[1].Width).IsEqualTo(30);
        await Assert.That(GeneratedCustomer.DbTableColumns[2].DbType).IsEqualTo(System.Data.DbType.Guid);
        await Assert.That(GeneratedCustomer.DbTableColumns[4].DbType).IsEqualTo(System.Data.DbType.Decimal);
        await Assert.That(GeneratedCustomer.DbTableColumns[5].DbType).IsEqualTo(System.Data.DbType.Boolean);
    }
}

/// <summary>A record whose schema, key, widths, and typed fields drive the generated DDL.</summary>
[Table("CUSTOMER", Schema = "sales")]
public partial record GeneratedCustomer
{
    [KeyField("id", Index = 0, Column = "CUSTOMER_ID")]
    public int Id { get; init; }

    [Field("name", Index = 1, Column = "NAME", Width = 30)]
    public string Name { get; init; } = string.Empty;

    [GuidField("external", Index = 2, Column = "EXT_ID")]
    public Guid External { get; init; }

    [DateField("dob", Index = 3, Column = "DOB")]
    public DateOnly DateOfBirth { get; init; }

    [NumericField("balance", Index = 4, Column = "BALANCE")]
    public decimal Balance { get; init; }

    [Field("active", Index = 5, Column = "ACTIVE")]
    public bool Active { get; init; }
}
