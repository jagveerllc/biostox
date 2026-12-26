using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Biostox.Infrastructure.Migrations.Intelligence
{
    /// <inheritdoc />
    public partial class StudyLocations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Recruiting",
                table: "DevelopmentPlaces",
                type: "boolean",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_DevelopmentPlaces_Label",
                table: "DevelopmentPlaces",
                column: "Label")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_DevelopmentPlaces_Label",
                table: "DevelopmentPlaces");

            migrationBuilder.DropColumn(
                name: "Recruiting",
                table: "DevelopmentPlaces");
        }
    }
}
