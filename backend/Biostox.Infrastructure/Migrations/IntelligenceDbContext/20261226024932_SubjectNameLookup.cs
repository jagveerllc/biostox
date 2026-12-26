using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Biostox.Infrastructure.Migrations.Intelligence
{
    /// <inheritdoc />
    public partial class SubjectNameLookup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_SubjectNames_Key",
                table: "SubjectNames",
                column: "Key");

            migrationBuilder.CreateIndex(
                name: "IX_SubjectNames_Key_Trigram",
                table: "SubjectNames",
                column: "Key")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SubjectNames_Key",
                table: "SubjectNames");

            migrationBuilder.DropIndex(
                name: "IX_SubjectNames_Key_Trigram",
                table: "SubjectNames");
        }
    }
}
