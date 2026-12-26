using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Biostox.Infrastructure.Migrations.Intelligence
{
    /// <inheritdoc />
    public partial class FdaDates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Developments_StudyDue_Id",
                table: "Developments");

            migrationBuilder.DropColumn(
                name: "StudyDue",
                table: "Developments");

            migrationBuilder.AddColumn<string>(
                name: "Due",
                table: "Developments",
                type: "text",
                nullable: true,
                computedColumnSql: "CASE \"Kind\" WHEN 'ClinicalStudy' THEN COALESCE(\"Facts\"->>'primaryCompletionDate', \"Facts\"->>'completionDate') WHEN 'FdaDate' THEN \"Facts\"->>'dueDate' END",
                stored: true);

            migrationBuilder.CreateIndex(
                name: "IX_Developments_Due_Id",
                table: "Developments",
                columns: new[] { "Due", "Id" },
                filter: "\"Due\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Developments_Due_Id",
                table: "Developments");

            migrationBuilder.DropColumn(
                name: "Due",
                table: "Developments");

            migrationBuilder.AddColumn<string>(
                name: "StudyDue",
                table: "Developments",
                type: "text",
                nullable: true,
                computedColumnSql: "CASE WHEN \"Kind\" = 'ClinicalStudy' THEN COALESCE(\"Facts\"->>'primaryCompletionDate', \"Facts\"->>'completionDate') END",
                stored: true);

            migrationBuilder.CreateIndex(
                name: "IX_Developments_StudyDue_Id",
                table: "Developments",
                columns: new[] { "StudyDue", "Id" },
                filter: "\"StudyDue\" IS NOT NULL");
        }
    }
}
