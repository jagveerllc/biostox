using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Biostox.Infrastructure.Migrations.Intelligence
{
    /// <inheritdoc />
    public partial class Notes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RecordCards",
                columns: table => new
                {
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    DevelopmentId = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    AssigneeId = table.Column<Guid>(type: "uuid", nullable: true),
                    Tags = table.Column<List<string>>(type: "text[]", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecordCards", x => new { x.WorkspaceId, x.DevelopmentId });
                    table.ForeignKey(
                        name: "FK_RecordCards_Developments_DevelopmentId",
                        column: x => x.DevelopmentId,
                        principalTable: "Developments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RecordNotes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    DevelopmentId = table.Column<string>(type: "character varying(160)", nullable: false),
                    AuthorId = table.Column<Guid>(type: "uuid", nullable: false),
                    Text = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    EditedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecordNotes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RecordNotes_RecordCards_WorkspaceId_DevelopmentId",
                        columns: x => new { x.WorkspaceId, x.DevelopmentId },
                        principalTable: "RecordCards",
                        principalColumns: new[] { "WorkspaceId", "DevelopmentId" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RecordCards_AssigneeId",
                table: "RecordCards",
                column: "AssigneeId");

            migrationBuilder.CreateIndex(
                name: "IX_RecordCards_DevelopmentId",
                table: "RecordCards",
                column: "DevelopmentId");

            migrationBuilder.CreateIndex(
                name: "IX_RecordCards_WorkspaceId_UpdatedAt",
                table: "RecordCards",
                columns: new[] { "WorkspaceId", "UpdatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_RecordNotes_AuthorId",
                table: "RecordNotes",
                column: "AuthorId");

            migrationBuilder.CreateIndex(
                name: "IX_RecordNotes_WorkspaceId_DevelopmentId",
                table: "RecordNotes",
                columns: new[] { "WorkspaceId", "DevelopmentId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RecordNotes");

            migrationBuilder.DropTable(
                name: "RecordCards");
        }
    }
}
