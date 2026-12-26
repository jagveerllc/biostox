using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Biostox.Infrastructure.Migrations.Intelligence
{
    /// <inheritdoc />
    public partial class ReadLabels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Read the earlier approvals again now, for their labels, rather than in up to 30 days.
            migrationBuilder.Sql("""UPDATE "SourceStates" SET "Cursor" = NULL, "NextRunAt" = now() WHERE "Key" = 'openfda-history';""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
