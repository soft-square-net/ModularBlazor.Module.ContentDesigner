using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Data.Migrations.Oracle
{
    /// <summary>
    /// Oracle only. The module's JSON columns go from NVARCHAR2(2000), which Oracle gives a string without a length, to
    /// NCLOB: views, a block template's content and migration record and a dock layout are often longer, and could not be
    /// saved. The other engines' columns never had a limit.
    /// <para>
    /// Oracle cannot alter NVARCHAR2 to NCLOB or back (ORA-22858), so each column is rebuilt: a new column, the values
    /// copied, the old one dropped, the new one renamed. Down refuses (ORA-20000) while a value is longer than 2000
    /// characters: it would have to cut it, and cut JSON cannot be read again.
    /// </para>
    /// </summary>
    public partial class OracleLongJson : Migration
    {
        private static readonly (string Table, string Column, bool Required)[] Columns =
        [
            ("contentdesigner_post_designs", "DraftJson", true),
            ("contentdesigner_post_designs", "PublishedJson", false),
            ("contentdesigner_post_design_revisions", "ViewsJson", true),
            ("contentdesigner_document_templates", "ViewsJson", true),
            ("contentdesigner_block_templates", "ContentJson", false),
            ("contentdesigner_block_templates", "MigrationJson", false),
            ("contentdesigner_studio_layout_defaults", "Layout", false),
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var (table, column, required) in Columns)
                Rebuild(migrationBuilder, table, column, required, "NCLOB", $"\"{column}\"");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Before the first ALTER, and for every column: Oracle commits each ALTER as it runs, so finding a long value
            // later would leave the schema half way back.
            migrationBuilder.Sql(RefuseLongValues());
            foreach (var (table, column, required) in Columns)
                Rebuild(migrationBuilder, table, column, required, "NVARCHAR2(2000)", $"TO_NCHAR(\"{column}\")");
        }

        /// <summary>Replaces <paramref name="column"/> with a column of <paramref name="type"/> holding <paramref name="copy"/>.</summary>
        private static void Rebuild(MigrationBuilder migrationBuilder, string table, string column, bool required, string type, string copy)
        {
            var next = column + "_next";
            migrationBuilder.Sql($"ALTER TABLE \"{table}\" ADD (\"{next}\" {type})");
            migrationBuilder.Sql($"UPDATE \"{table}\" SET \"{next}\" = {copy}");
            migrationBuilder.Sql($"ALTER TABLE \"{table}\" DROP COLUMN \"{column}\"");
            migrationBuilder.Sql($"ALTER TABLE \"{table}\" RENAME COLUMN \"{next}\" TO \"{column}\"");
            if (required) migrationBuilder.Sql($"ALTER TABLE \"{table}\" MODIFY (\"{column}\" NOT NULL)");
        }

        /// <summary>A block that fails, naming each column and its rows, when a value does not fit NVARCHAR2(2000).</summary>
        private static string RefuseLongValues()
        {
            var checks = Columns.Select(c =>
                $"  SELECT COUNT(*) INTO n FROM \"{c.Table}\" WHERE LENGTH(\"{c.Column}\") > 2000;\n" +
                $"  IF n > 0 THEN too_long := too_long || ' {c.Table}.{c.Column} (rows: ' || n || ')'; END IF;\n");
            return "DECLARE\n" +
                   "  n NUMBER;\n" +
                   "  too_long VARCHAR2(1500);\n" +
                   "BEGIN\n" +
                   string.Concat(checks) +
                   "  IF too_long IS NOT NULL THEN\n" +
                   "    RAISE_APPLICATION_ERROR(-20000, 'OracleLongJson was not reverted and nothing was changed: values longer " +
                   "than 2000 characters do not fit NVARCHAR2(2000). Shorten or delete them first:' || too_long);\n" +
                   "  END IF;\n" +
                   "END;";
        }
    }
}
