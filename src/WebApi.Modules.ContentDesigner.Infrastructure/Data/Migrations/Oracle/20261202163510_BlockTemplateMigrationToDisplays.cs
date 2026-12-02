using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Data.Migrations.Oracle
{
    /// <inheritdoc />
    public partial class BlockTemplateMigrationToDisplays : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "MigratedAt",
                table: "contentdesigner_block_templates",
                type: "TIMESTAMP(7) WITH TIME ZONE",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MigratedTo",
                table: "contentdesigner_block_templates",
                type: "NVARCHAR2(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MigrationJson",
                table: "contentdesigner_block_templates",
                type: "NVARCHAR2(2000)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MigratedAt",
                table: "contentdesigner_block_templates");

            migrationBuilder.DropColumn(
                name: "MigratedTo",
                table: "contentdesigner_block_templates");

            migrationBuilder.DropColumn(
                name: "MigrationJson",
                table: "contentdesigner_block_templates");
        }
    }
}
