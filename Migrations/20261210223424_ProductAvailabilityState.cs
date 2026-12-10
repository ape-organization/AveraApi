using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PharmacyAPI.Migrations
{
    /// <inheritdoc />
    public partial class ProductAvailabilityState : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // IsAvailable + AlwaysAvailable become one 3-state column:
            // 0 = ByStock, 1 = AlwaysAvailable, 2 = Unavailable.
            migrationBuilder.AddColumn<int>(
                name: "Availability",
                table: "Products",
                type: "int",
                nullable: false,
                defaultValue: 0);

            // Switched off wins over always available, as it did before.
            migrationBuilder.Sql(
                """
                UPDATE Products
                SET Availability = CASE
                    WHEN IsAvailable = 0 THEN 2
                    WHEN AlwaysAvailable = 1 THEN 1
                    ELSE 0
                END
                """);

            migrationBuilder.DropColumn(
                name: "AlwaysAvailable",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "IsAvailable",
                table: "Products");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AlwaysAvailable",
                table: "Products",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsAvailable",
                table: "Products",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.Sql(
                """
                UPDATE Products
                SET AlwaysAvailable = CASE WHEN Availability = 1 THEN 1 ELSE 0 END,
                    IsAvailable = CASE WHEN Availability = 2 THEN 0 ELSE 1 END
                """);

            migrationBuilder.DropColumn(
                name: "Availability",
                table: "Products");
        }
    }
}
