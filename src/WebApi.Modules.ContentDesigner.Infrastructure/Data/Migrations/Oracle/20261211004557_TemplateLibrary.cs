using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Data.Migrations.Oracle
{
    /// <inheritdoc />
    public partial class TemplateLibrary : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DescriptionAr",
                table: "contentdesigner_document_templates",
                type: "NVARCHAR2(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NameAr",
                table: "contentdesigner_document_templates",
                type: "NVARCHAR2(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PreviewAssetId",
                table: "contentdesigner_document_templates",
                type: "NVARCHAR2(36)",
                maxLength: 36,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TagList",
                table: "contentdesigner_document_templates",
                type: "NVARCHAR2(1021)",
                maxLength: 1021,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateTable(
                name: "document_template_tags",
                columns: table => new
                {
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    Tag = table.Column<string>(type: "NVARCHAR2(50)", maxLength: 50, nullable: false),
                    DocumentTemplateId = table.Column<int>(type: "NUMBER(10)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_document_template_tags", x => x.Id);
                    table.ForeignKey(
                        name: "FK_document_template_tags_contentdesigner_document_templates_DocumentTemplateId",
                        column: x => x.DocumentTemplateId,
                        principalTable: "contentdesigner_document_templates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_document_template_tags_DocumentTemplateId_Tag",
                table: "document_template_tags",
                columns: new[] { "DocumentTemplateId", "Tag" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_document_template_tags_Tag",
                table: "document_template_tags",
                column: "Tag");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "document_template_tags");

            migrationBuilder.DropColumn(
                name: "DescriptionAr",
                table: "contentdesigner_document_templates");

            migrationBuilder.DropColumn(
                name: "NameAr",
                table: "contentdesigner_document_templates");

            migrationBuilder.DropColumn(
                name: "PreviewAssetId",
                table: "contentdesigner_document_templates");

            migrationBuilder.DropColumn(
                name: "TagList",
                table: "contentdesigner_document_templates");
        }
    }
}
