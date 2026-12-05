using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Data.Migrations.PostgreSql
{
    /// <inheritdoc />
    public partial class DesignRevisions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "RevisionCount",
                schema: "contentdesigner",
                table: "post_designs",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "post_design_revisions",
                schema: "contentdesigner",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PostDesignId = table.Column<int>(type: "integer", nullable: false),
                    PostId = table.Column<int>(type: "integer", nullable: false),
                    Number = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    ViewsJson = table.Column<string>(type: "text", nullable: false),
                    KindVersion = table.Column<int>(type: "integer", nullable: false),
                    DesignVersion = table.Column<int>(type: "integer", nullable: false),
                    PublishedVersion = table.Column<int>(type: "integer", nullable: true),
                    RestoredFrom = table.Column<int>(type: "integer", nullable: true),
                    TemplateId = table.Column<int>(type: "integer", nullable: true),
                    By = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_post_design_revisions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_post_design_revisions_post_designs_PostDesignId",
                        column: x => x.PostDesignId,
                        principalSchema: "contentdesigner",
                        principalTable: "post_designs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_post_design_revisions_PostDesignId",
                schema: "contentdesigner",
                table: "post_design_revisions",
                column: "PostDesignId");

            migrationBuilder.CreateIndex(
                name: "IX_post_design_revisions_TenantId",
                schema: "contentdesigner",
                table: "post_design_revisions",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_post_design_revisions_TenantId_PostDesignId_Number",
                schema: "contentdesigner",
                table: "post_design_revisions",
                columns: new[] { "TenantId", "PostDesignId", "Number" });

            migrationBuilder.CreateIndex(
                name: "IX_post_design_revisions_TenantId_PostId_Number",
                schema: "contentdesigner",
                table: "post_design_revisions",
                columns: new[] { "TenantId", "PostId", "Number" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "post_design_revisions",
                schema: "contentdesigner");

            migrationBuilder.DropColumn(
                name: "RevisionCount",
                schema: "contentdesigner",
                table: "post_designs");
        }
    }
}
