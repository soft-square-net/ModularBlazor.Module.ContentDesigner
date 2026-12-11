using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Data.Migrations.PostgreSql
{
    /// <inheritdoc />
    public partial class TemplateLibrary : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DescriptionAr",
                schema: "contentdesigner",
                table: "document_templates",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NameAr",
                schema: "contentdesigner",
                table: "document_templates",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PreviewAssetId",
                schema: "contentdesigner",
                table: "document_templates",
                type: "character varying(36)",
                maxLength: 36,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TagList",
                schema: "contentdesigner",
                table: "document_templates",
                type: "character varying(1021)",
                maxLength: 1021,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateTable(
                name: "document_template_tags",
                schema: "contentdesigner",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Tag = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    DocumentTemplateId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_document_template_tags", x => x.Id);
                    table.ForeignKey(
                        name: "FK_document_template_tags_document_templates_DocumentTemplateId",
                        column: x => x.DocumentTemplateId,
                        principalSchema: "contentdesigner",
                        principalTable: "document_templates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_document_template_tags_DocumentTemplateId_Tag",
                schema: "contentdesigner",
                table: "document_template_tags",
                columns: new[] { "DocumentTemplateId", "Tag" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_document_template_tags_Tag",
                schema: "contentdesigner",
                table: "document_template_tags",
                column: "Tag");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "document_template_tags",
                schema: "contentdesigner");

            migrationBuilder.DropColumn(
                name: "DescriptionAr",
                schema: "contentdesigner",
                table: "document_templates");

            migrationBuilder.DropColumn(
                name: "NameAr",
                schema: "contentdesigner",
                table: "document_templates");

            migrationBuilder.DropColumn(
                name: "PreviewAssetId",
                schema: "contentdesigner",
                table: "document_templates");

            migrationBuilder.DropColumn(
                name: "TagList",
                schema: "contentdesigner",
                table: "document_templates");
        }
    }
}
