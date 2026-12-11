using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Data.Migrations.Oracle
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
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    Workspace = table.Column<string>(type: "NVARCHAR2(16)", maxLength: 16, nullable: false),
                    Layout = table.Column<string>(type: "NVARCHAR2(2000)", nullable: true),
                    Hidden = table.Column<string>(type: "NVARCHAR2(2000)", maxLength: 2000, nullable: false),
                    UpdatedBy = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_contentdesigner_studio_layout_defaults", x => x.Id);
                });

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
