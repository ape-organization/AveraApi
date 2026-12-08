using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PharmacyAPI.Migrations
{
    /// <inheritdoc />
    public partial class ProductIsAvailable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Existing products start switched on; until now the admin
            // switch was overwritten by the real stock, so there's no
            // stored "off" to carry over.
            migrationBuilder.AddColumn<bool>(
                name: "IsAvailable",
                table: "Products",
                type: "bit",
                nullable: false,
                defaultValue: true);

            // Recalculate IsInStock for every product once. Products created
            // before stock receipts existed kept IsInStock = 1 with no stock
            // received, so the store showed them but checkout rejected them.
            // Same rule as StockService.RefreshStockStatus
            // (OrderStatus.Cancelled = 5).
            migrationBuilder.Sql("""
                UPDATE p
                SET IsInStock =
                    CASE WHEN p.IsAvailable = 1 AND (
                            p.AlwaysAvailable = 1 OR
                            ISNULL((SELECT SUM(i.Quantity)
                                    FROM StockTransactionItems i
                                    WHERE i.ProductId = p.Id), 0)
                          - ISNULL((SELECT SUM(oi.Quantity)
                                    FROM OrderItems oi
                                    JOIN Orders o ON o.Id = oi.OrderId
                                    WHERE oi.ProductId = p.Id AND o.Status <> 5), 0) > 0)
                         THEN 1 ELSE 0 END
                FROM Products p;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsAvailable",
                table: "Products");
        }
    }
}
