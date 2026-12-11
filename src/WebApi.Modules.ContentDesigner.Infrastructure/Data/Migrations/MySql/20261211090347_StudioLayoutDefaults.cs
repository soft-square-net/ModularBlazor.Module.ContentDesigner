using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Data.Migrations.MySql
{
    /// <inheritdoc />
    public partial class StudioLayoutDefaults : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "contentdesigner_studio_layout_defaults",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Workspace = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    Layout = table.Column<string>(type: "longtext", nullable: true),
                    Hidden = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: false),
                    UpdatedBy = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_contentdesigner_studio_layout_defaults", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_contentdesigner_studio_layout_defaults_TenantId",
                table: "contentdesigner_studio_layout_defaults",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_contentdesigner_studio_layout_defaults_TenantId_Workspace",
                table: "contentdesigner_studio_layout_defaults",
                columns: new[] { "TenantId", "Workspace" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "contentdesigner_studio_layout_defaults");
        }
    }
}
