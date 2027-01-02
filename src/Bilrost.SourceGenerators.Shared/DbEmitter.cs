namespace Bilrost.SourceGenerators.Shared;

using System.Text;
using Microsoft.CodeAnalysis;

/// <summary>
/// Emits the database side of a mapped record: the named parameter factory, the value binder, and a
/// writer factory. The provider-neutral parameter factory calls <c>connection.CreateParameter()</c>,
/// so no <c>NewParameter</c> helper is written by hand for any provider.
/// </summary>
internal static class DbEmitter
{
    public static readonly DiagnosticDescriptor NotPartial = new DiagnosticDescriptor(
        "BDB001", "Mapped record is not partial",
        "Record {0} carries [Field] attributes and must be declared partial for the database generator", "Bilrost.Mapping", DiagnosticSeverity.Warning, true);

    public static readonly DiagnosticDescriptor NestedNotSupported = new DiagnosticDescriptor(
        "BDB002", "Nested record is not supported",
        "Record {0} is nested; declare it at namespace level to generate its database binding", "Bilrost.Mapping", DiagnosticSeverity.Warning, true);

    public static readonly DiagnosticDescriptor MissingPosition = new DiagnosticDescriptor(
        "BDB003", "Field position is missing",
        "Member {0}.{1} carries [Field] without an Index; the database binding skips it", "Bilrost.Mapping", DiagnosticSeverity.Warning, true);

    public static readonly DiagnosticDescriptor TypeNotSupported = new DiagnosticDescriptor(
        "BDB004", "Field type is not supported",
        "Member {0}.{1} of type {2} has no default database type; set DbType on the [Field] attribute", "Bilrost.Mapping", DiagnosticSeverity.Info, true);

    public static readonly DiagnosticDescriptor MissingKey = new DiagnosticDescriptor(
        "BDB005", "Table key is missing",
        "Record {0} has no [KeyField]; the UPDATE and DELETE statements are not emitted", "Bilrost.Mapping", DiagnosticSeverity.Warning, true);

    public static readonly DiagnosticDescriptor MissingTableName = new DiagnosticDescriptor(
        "BDB006", "Table name is missing",
        "Record {0} carries no [Table]; the record name is used as the table name", "Bilrost.Mapping", DiagnosticSeverity.Info, true);

    public static readonly DiagnosticDescriptor NothingToSet = new DiagnosticDescriptor(
        "BDB007", "Update statement has no field to set",
        "Record {0} has only key fields; the UPDATE statement is not emitted", "Bilrost.Mapping", DiagnosticSeverity.Info, true);

    public static void Emit(SourceProductionContext context, TypeModel type, bool hasDataReference)
    {
        var full = type.FullDisplayName;
        var emitDdl = hasDataReference;

        if (type.IsNested)
        {
            context.ReportDiagnostic(Diagnostic.Create(NestedNotSupported, type.Type.Locations[0], full));
            return;
        }

        if (!type.IsPartial)
        {
            context.ReportDiagnostic(Diagnostic.Create(NotPartial, type.Type.Locations[0], full));
            return;
        }

        var fields = new System.Collections.Generic.List<FieldModel>();
        foreach (var field in type.Ordered())
        {
            if (field.ReadOnly)
            {
                continue;
            }

            if (field.Index < 0)
            {
                context.ReportDiagnostic(Diagnostic.Create(MissingPosition, type.Type.Locations[0], full, field.MemberName));
                continue;
            }

            fields.Add(field);
        }

        if (fields.Count == 0)
        {
            return;
        }

        var table = type.TableName ?? type.SimpleName;
        if (type.TableName is null)
        {
            context.ReportDiagnostic(Diagnostic.Create(MissingTableName, type.Type.Locations[0], full));
        }

        var qualified = type.TableSchema is null ? table : type.TableSchema + "." + table;

        var keys = new System.Collections.Generic.List<FieldModel>();
        var sets = new System.Collections.Generic.List<FieldModel>();
        foreach (var field in fields)
        {
            if (field.IsKey)
            {
                keys.Add(field);
            }
            else
            {
                sets.Add(field);
            }
        }

        var hasKey = keys.Count > 0;
        if (!hasKey)
        {
            context.ReportDiagnostic(Diagnostic.Create(MissingKey, type.Type.Locations[0], full));
        }

        if (hasKey && sets.Count == 0)
        {
            context.ReportDiagnostic(Diagnostic.Create(NothingToSet, type.Type.Locations[0], full));
        }

        // Columns in the declared order, skipping write-only fields: what a SELECT reads back.
        var columns = new System.Collections.Generic.List<string>();
        var tableColumns = new System.Collections.Generic.List<string>();
        foreach (var field in type.Ordered())
        {
            if (!field.WriteOnly && field.Index >= 0)
            {
                var column = field.Column ?? field.Name;
                columns.Add(column);

                var columnType = field.DbTypeDisplay ?? MappingReader.DefaultDbType(field.MemberTypeDisplay) ?? "System.Data.DbType.Object";
                tableColumns.Add("new Bilrost.Data.TableColumn(" + MappingReader.Literal(column) + ", " + columnType + ", "
                    + (field.Width > 0 ? field.Width.ToString(System.Globalization.CultureInfo.InvariantCulture) : "null")
                    + ", " + (field.IsKey ? "true" : "false") + ")");
            }
        }

        var insert = new StringBuilder("INSERT INTO ").Append(qualified).Append(" (");
        var values = new StringBuilder(" VALUES (");
        for (int i = 0; i < fields.Count; i++)
        {
            if (i > 0)
            {
                insert.Append(", ");
                values.Append(", ");
            }

            insert.Append(fields[i].Column ?? fields[i].Name);
            values.Append("@").Append(fields[i].Column ?? fields[i].Name);
        }

        insert.Append(")");
        values.Append(")");
        insert.Append(values);

        var update = new StringBuilder("UPDATE ").Append(qualified).Append(" SET ");
        for (int i = 0; i < sets.Count; i++)
        {
            if (i > 0)
            {
                update.Append(", ");
            }

            update.Append(sets[i].Column ?? sets[i].Name).Append(" = @").Append(sets[i].Column ?? sets[i].Name);
        }

        var where = new StringBuilder(" WHERE ");
        for (int i = 0; i < keys.Count; i++)
        {
            if (i > 0)
            {
                where.Append(" AND ");
            }

            where.Append(keys[i].Column ?? keys[i].Name).Append(" = @").Append(keys[i].Column ?? keys[i].Name);
        }

        var delete = new StringBuilder("DELETE FROM ").Append(qualified).Append(where);

        var select = new StringBuilder("SELECT ").Append(string.Join(", ", columns)).Append(" FROM ").Append(qualified);

        var create = new StringBuilder();
        var names = new StringBuilder();
        var bind = new StringBuilder();
        var slot = 0;

        create.Append("            var command = connection.CreateCommand();\n");

        foreach (var field in fields)
        {
            var parameter = "p" + slot;
            create.Append("            var ").Append(parameter).Append(" = command.CreateParameter();\n");
            create.Append("            ").Append(parameter).Append(".ParameterName = ").Append(MappingReader.Literal(field.Column ?? field.Name)).Append(";\n");

            var dbType = field.DbTypeDisplay ?? MappingReader.DefaultDbType(field.MemberTypeDisplay);
            if (dbType is null)
            {
                dbType = "System.Data.DbType.Object";
                context.ReportDiagnostic(Diagnostic.Create(TypeNotSupported, type.Type.Locations[0], full, field.MemberName, field.MemberTypeDisplay));
            }

            create.Append("            ").Append(parameter).Append(".DbType = ").Append(dbType).Append(";\n");

            if (slot > 0)
            {
                names.Append(", ");
            }

            names.Append(parameter);
            slot++;

            bind.Append("            parameters[").Append(field.Index.ToString()).Append("].Value = ").Append(Values(field)).Append(";\n");
        }

        var code = new StringBuilder();
        code.Append("// <auto-generated/> registered by Bilrost.Data.SourceGenerators\n");
        code.Append("#nullable enable\n");
        if (type.Namespace is not null)
        {
            code.Append("namespace ").Append(type.Namespace).Append(";\n\n");
        }

        code.Append(type.Accessibility).Append(" partial ").Append(type.Keyword).Append(' ').Append(type.SimpleName).Append('\n').Append("{\n");
        code.Append("    /// <summary>Creates the named parameters of the statement once on the connection.</summary>\n");
        code.Append("    public static System.Func<System.Data.Common.DbConnection, System.Data.Common.DbParameter[]> DbParameters { get; } =\n");
        code.Append("        static (System.Data.Common.DbConnection connection) =>\n        {\n");
        code.Append(create);
        code.Append("            return new System.Data.Common.DbParameter[] { ").Append(names).Append(" };\n        };\n\n");
        code.Append("    /// <summary>Rewrites the parameter values from one record.</summary>\n");
        code.Append("    public static System.Action<").Append(full).Append(", System.Span<System.Data.Common.DbParameter>> DbBinder { get; } =\n");
        code.Append("        static (").Append(full).Append(" item, System.Span<System.Data.Common.DbParameter> parameters) =>\n        {\n");
        code.Append(bind);
        code.Append("        };\n\n");
        code.Append("    /// <summary>Target table of the generated statements, schema-qualified when the record declares a schema.</summary>\n");
        code.Append("    public static string DbTable { get; } = ").Append(MappingReader.Literal(qualified)).Append(";\n\n");
        code.Append("    /// <summary>Column names in the declared [Field] order, skipping write-only fields.</summary>\n");
        code.Append("    public static System.Collections.Generic.IReadOnlyList<string> DbColumns { get; } = new string[] { ");
        for (int i = 0; i < columns.Count; i++)
        {
            code.Append(i > 0 ? ", " : "").Append(MappingReader.Literal(columns[i]));
        }

        code.Append(" };\n\n");
        if (emitDdl)
        {
            code.Append("    /// <summary>Schema declared by <c>[Table]</c>; null when the record declares none.</summary>\n");
            code.Append("    public static string? DbSchema { get; } = ").Append(type.TableSchema is null ? "null" : MappingReader.Literal(type.TableSchema)).Append(";\n\n");
            code.Append("    /// <summary>Table name declared by <c>[Table]</c>, without the schema qualification.</summary>\n");
            code.Append("    public static string DbTableName { get; } = ").Append(MappingReader.Literal(table)).Append(";\n\n");
            code.Append("    /// <summary>Mapped columns with their database types, widths, and key flags.</summary>\n");
            code.Append("    public static System.Collections.Generic.IReadOnlyList<Bilrost.Data.TableColumn> DbTableColumns { get; } = new Bilrost.Data.TableColumn[] { ");
            for (int i = 0; i < tableColumns.Count; i++)
            {
                code.Append(i > 0 ? ", " : "").Append(tableColumns[i]);
            }

            code.Append(" };\n\n");
            code.Append("    /// <summary>Idempotent CREATE TABLE for this record on the target engine, typed by that engine.</summary>\n");
            code.Append("    /// <param name=\"dialect\">Dialect of the engine the step writes to.</param>\n");
            code.Append("    public static string NewDbCreateTableSql(Bilrost.Data.ISqlDialect dialect)\n");
            code.Append("        => dialect.CreateTableSql(DbSchema, DbTableName, DbTableColumns);\n\n");
            code.Append("    /// <summary>Idempotent DROP TABLE for this record on the target engine.</summary>\n");
            code.Append("    /// <param name=\"dialect\">Dialect of the engine the step writes to.</param>\n");
            code.Append("    public static string NewDbDropTableSql(Bilrost.Data.ISqlDialect dialect)\n");
            code.Append("        => dialect.DropTableSql(DbSchema, DbTableName);\n\n");
        }

        code.Append("    /// <summary>Statement that inserts one record, named by the declared columns.</summary>\n");
        code.Append("    public static string InsertSql { get; } = ").Append(MappingReader.Literal(insert.ToString())).Append(";\n\n");
        code.Append("    /// <summary>Statement that reads the mapped columns back.</summary>\n");
        code.Append("    public static string SelectSql { get; } = ").Append(MappingReader.Literal(select.ToString())).Append(";\n\n");

        if (hasKey)
        {
            code.Append("    /// <summary>Statement that deletes the record matching the key columns.</summary>\n");
            code.Append("    public static string DeleteSql { get; } = ").Append(MappingReader.Literal(delete.ToString())).Append(";\n\n");
            code.Append("    /// <summary>Creates the writer of the generated INSERT statement.</summary>\n");
            code.Append("    /// <param name=\"connectionFactory\">Opens the connection once for the step.</param>\n");
            code.Append("    /// <param name=\"transactional\">When true, a transaction is opened on the connection.</param>\n");
            code.Append("    public static Bilrost.Items.DbBatchItemWriter<").Append(full).Append("> NewDbInsertWriter(\n");
            code.Append("        System.Func<System.Data.Common.DbConnection> connectionFactory, bool transactional = true)\n");
            code.Append("        => new Bilrost.Items.DbBatchItemWriter<").Append(full).Append(">(connectionFactory, InsertSql, DbParameters, DbBinder, transactional);\n\n");
            code.Append("    /// <summary>Creates the writer of the generated DELETE statement.</summary>\n");
            code.Append("    /// <param name=\"connectionFactory\">Opens the connection once for the step.</param>\n");
            code.Append("    /// <param name=\"transactional\">When true, a transaction is opened on the connection.</param>\n");
            code.Append("    public static Bilrost.Items.DbBatchItemWriter<").Append(full).Append("> NewDbDeleteWriter(\n");
            code.Append("        System.Func<System.Data.Common.DbConnection> connectionFactory, bool transactional = true)\n");
            code.Append("        => new Bilrost.Items.DbBatchItemWriter<").Append(full).Append(">(connectionFactory, DeleteSql, DbParameters, DbBinder, transactional);\n\n");
        }

        if (hasKey && sets.Count > 0)
        {
            code.Append("    /// <summary>Statement that updates the non-key columns of the record matching the key columns.</summary>\n");
            code.Append("    public static string UpdateSql { get; } = ").Append(MappingReader.Literal(update.Append(where).ToString())).Append(";\n\n");
            code.Append("    /// <summary>Creates the writer of the generated UPDATE statement.</summary>\n");
            code.Append("    /// <param name=\"connectionFactory\">Opens the connection once for the step.</param>\n");
            code.Append("    /// <param name=\"transactional\">When true, a transaction is opened on the connection.</param>\n");
            code.Append("    public static Bilrost.Items.DbBatchItemWriter<").Append(full).Append("> NewDbUpdateWriter(\n");
            code.Append("        System.Func<System.Data.Common.DbConnection> connectionFactory, bool transactional = true)\n");
            code.Append("        => new Bilrost.Items.DbBatchItemWriter<").Append(full).Append(">(connectionFactory, UpdateSql, DbParameters, DbBinder, transactional);\n\n");
        }

        code.Append("    /// <summary>Creates the writer for the mapped statement, with the generated parameters and binder.</summary>\n");
        code.Append("    /// <param name=\"connectionFactory\">Opens the connection once for the step.</param>\n");
        code.Append("    /// <param name=\"sql\">Statement text, cached once.</param>\n");
        code.Append("    /// <param name=\"transactional\">When true, a transaction is opened on the connection.</param>\n");
        code.Append("    public static Bilrost.Items.DbBatchItemWriter<").Append(full).Append("> NewDbWriter(\n");
        code.Append("        System.Func<System.Data.Common.DbConnection> connectionFactory, string sql, bool transactional = true)\n");
        code.Append("        => new Bilrost.Items.DbBatchItemWriter<").Append(full).Append(">(connectionFactory, sql, DbParameters, DbBinder, transactional);\n");
        code.Append("}\n");

        context.AddSource(type.SimpleName + ".Db.g.cs", Microsoft.CodeAnalysis.Text.SourceText.From(code.ToString(), System.Text.Encoding.UTF8));
    }

    private static string Values(FieldModel field)
    {
        var access = "item." + field.MemberName;
        return field.MemberTypeDisplay switch
        {
            "System.DateOnly" => access + ".ToDateTime(new System.TimeOnly(0))",
            "System.TimeOnly" => access + ".ToDateTime(new System.TimeOnly(0))",
            _ => access,
        };
    }
}