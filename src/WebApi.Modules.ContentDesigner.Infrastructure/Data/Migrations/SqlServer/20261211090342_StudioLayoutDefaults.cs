using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Data.Migrations.SqlServer
{
    /// <inheritdoc />
    public partial class StudioLayoutDefaults : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "studio_layout_defaults",
                schema: "contentdesigner",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Workspace = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    Layout = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Hidden = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_studio_layout_defaults", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_studio_layout_defaults_TenantId",
                schema: "contentdesigner",
                table: "studio_layout_defaults",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_studio_layout_defaults_TenantId_Workspace",
                schema: "contentdesigner",
                table: "studio_layout_defaults",
                columns: new[] { "TenantId", "Workspace" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "studio_layout_defaults",
                schema: "contentdesigner");
        }
    }
}
