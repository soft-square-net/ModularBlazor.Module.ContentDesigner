using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Data.Migrations.SqlServer
{
    /// <inheritdoc />
    public partial class BlockTemplateMigrationToDisplays : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "MigratedAt",
                schema: "contentdesigner",
                table: "block_templates",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MigratedTo",
                schema: "contentdesigner",
                table: "block_templates",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MigrationJson",
                schema: "contentdesigner",
                table: "block_templates",
                type: "nvarchar(max)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MigratedAt",
                schema: "contentdesigner",
                table: "block_templates");

            migrationBuilder.DropColumn(
                name: "MigratedTo",
                schema: "contentdesigner",
                table: "block_templates");

            migrationBuilder.DropColumn(
                name: "MigrationJson",
                schema: "contentdesigner",
                table: "block_templates");
        }
    }
}
