using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Biostox.Infrastructure.Migrations.Intelligence
{
    /// <inheritdoc />
    public partial class SubjectNames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "PK_DevelopmentSubjects",
                table: "DevelopmentSubjects");

            migrationBuilder.AddColumn<string>(
                name: "SameAsId",
                table: "Subjects",
                type: "character varying(160)",
                maxLength: 160,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NameId",
                table: "DevelopmentSubjects",
                type: "character varying(160)",
                maxLength: 160,
                nullable: true);

            // Every link named what it means until now.
            migrationBuilder.Sql("""UPDATE "DevelopmentSubjects" SET "NameId" = "SubjectId";""");
            migrationBuilder.AlterColumn<string>(
                name: "NameId",
                table: "DevelopmentSubjects",
                type: "character varying(160)",
                maxLength: 160,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(160)",
                oldMaxLength: 160,
                oldNullable: true);

            migrationBuilder.AddPrimaryKey(
                name: "PK_DevelopmentSubjects",
                table: "DevelopmentSubjects",
                columns: new[] { "DevelopmentId", "NameId", "Relation" });

            migrationBuilder.CreateTable(
                name: "SubjectNames",
                columns: table => new
                {
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Key = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    SubjectId = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Label = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Basis = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubjectNames", x => new { x.Kind, x.Key });
                    table.ForeignKey(
                        name: "FK_SubjectNames_Subjects_SubjectId",
                        column: x => x.SubjectId,
                        principalTable: "Subjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SubjectNameSuggestions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    SubjectId = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    SubjectLabel = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Reason = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    Model = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ReviewedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    ReviewedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubjectNameSuggestions", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Subjects_SameAsId",
                table: "Subjects",
                column: "SameAsId");

            migrationBuilder.CreateIndex(
                name: "IX_DevelopmentSubjects_NameId",
                table: "DevelopmentSubjects",
                column: "NameId");

            migrationBuilder.CreateIndex(
                name: "IX_SubjectNames_SubjectId",
                table: "SubjectNames",
                column: "SubjectId");

            migrationBuilder.CreateIndex(
                name: "IX_SubjectNameSuggestions_Kind_Name",
                table: "SubjectNameSuggestions",
                columns: new[] { "Kind", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SubjectNameSuggestions_Status_CreatedAt_Id",
                table: "SubjectNameSuggestions",
                columns: new[] { "Status", "CreatedAt", "Id" },
                descending: new[] { false, true, true });

            migrationBuilder.AddForeignKey(
                name: "FK_DevelopmentSubjects_Subjects_NameId",
                table: "DevelopmentSubjects",
                column: "NameId",
                principalTable: "Subjects",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Subjects_Subjects_SameAsId",
                table: "Subjects",
                column: "SameAsId",
                principalTable: "Subjects",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_DevelopmentSubjects_Subjects_NameId",
                table: "DevelopmentSubjects");

            migrationBuilder.DropForeignKey(
                name: "FK_Subjects_Subjects_SameAsId",
                table: "Subjects");

            migrationBuilder.DropTable(
                name: "SubjectNames");

            migrationBuilder.DropTable(
                name: "SubjectNameSuggestions");

            migrationBuilder.DropIndex(
                name: "IX_Subjects_SameAsId",
                table: "Subjects");

            migrationBuilder.DropPrimaryKey(
                name: "PK_DevelopmentSubjects",
                table: "DevelopmentSubjects");

            migrationBuilder.DropIndex(
                name: "IX_DevelopmentSubjects_NameId",
                table: "DevelopmentSubjects");

            migrationBuilder.DropColumn(
                name: "SameAsId",
                table: "Subjects");

            // A record can name one drug twice, under two names: the older version stores what it means once.
            migrationBuilder.Sql(
                """
                DELETE FROM "DevelopmentSubjects" a USING "DevelopmentSubjects" b
                WHERE a."DevelopmentId" = b."DevelopmentId" AND a."SubjectId" = b."SubjectId" AND a."Relation" = b."Relation" AND a."NameId" > b."NameId";
                """);

            migrationBuilder.DropColumn(
                name: "NameId",
                table: "DevelopmentSubjects");

            migrationBuilder.AddPrimaryKey(
                name: "PK_DevelopmentSubjects",
                table: "DevelopmentSubjects",
                columns: new[] { "DevelopmentId", "SubjectId", "Relation" });
        }
    }
}
