using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Data.Migrations.Oracle
{
    /// <inheritdoc />
    public partial class DesignRevisions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "RevisionCount",
                table: "contentdesigner_post_designs",
                type: "NUMBER(10)",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "contentdesigner_post_design_revisions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    PostDesignId = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    PostId = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    Number = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    Kind = table.Column<string>(type: "NVARCHAR2(16)", maxLength: 16, nullable: false),
                    ViewsJson = table.Column<string>(type: "NVARCHAR2(2000)", nullable: false),
                    KindVersion = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    DesignVersion = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    PublishedVersion = table.Column<int>(type: "NUMBER(10)", nullable: true),
                    RestoredFrom = table.Column<int>(type: "NUMBER(10)", nullable: true),
                    TemplateId = table.Column<int>(type: "NUMBER(10)", nullable: true),
                    By = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    At = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_contentdesigner_post_design_revisions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_contentdesigner_post_design_revisions_contentdesigner_post_designs_PostDesignId",
                        column: x => x.PostDesignId,
                        principalTable: "contentdesigner_post_designs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_contentdesigner_post_design_revisions_PostDesignId",
                table: "contentdesigner_post_design_revisions",
                column: "PostDesignId");

            migrationBuilder.CreateIndex(
                name: "IX_contentdesigner_post_design_revisions_TenantId",
                table: "contentdesigner_post_design_revisions",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_contentdesigner_post_design_revisions_TenantId_PostDesignId_Number",
                table: "contentdesigner_post_design_revisions",
                columns: new[] { "TenantId", "PostDesignId", "Number" });

            migrationBuilder.CreateIndex(
                name: "IX_contentdesigner_post_design_revisions_TenantId_PostId_Number",
                table: "contentdesigner_post_design_revisions",
                columns: new[] { "TenantId", "PostId", "Number" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "contentdesigner_post_design_revisions");

            migrationBuilder.DropColumn(
                name: "RevisionCount",
                table: "contentdesigner_post_designs");
        }
    }
}
