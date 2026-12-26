using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Biostox.Infrastructure.Migrations.Workspaces
{
    /// <inheritdoc />
    public partial class DropOldApiKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Safe since 0.25.0
            migrationBuilder.DropTable(name: "AgentTokens");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The old keys are gone, and no version that this can go back to reads them.
        }
    }
}
