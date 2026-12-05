using PharmacyAPI.Models.RequestsModels;
using PharmacyAPI.Models.Responses;

namespace PharmacyAPI.Services.Interfaces
{
    public interface IStockService
    {
        Task<StockTransactionDto> ReceiveStock(
            CreateStockTransactionDto dto,
            CancellationToken cancellationToken = default);

        Task<PagedResponse<StockTransactionDto>> GetTransactions(
            int page = 1,
            int pageSize = 50,
            CancellationToken cancellationToken = default);

        Task<StockTransactionDto?> GetTransaction(
            int id,
            CancellationToken cancellationToken = default);

        Task<bool> SetPaidFromCash(
            int id,
            bool paidFromCash,
            CancellationToken cancellationToken = default);

        Task<List<ProductStockDto>> GetRemainingStock(
            int? productId = null,
            CancellationToken cancellationToken = default);

        // The methods below must run inside a database transaction
        // opened by the caller.

        /// <summary>
        /// Locks the product rows until the transaction ends, so concurrent
        /// orders/receipts for the same products run one after another.
        /// </summary>
        Task LockProducts(
            IEnumerable<int> productIds,
            CancellationToken cancellationToken = default);

        Task<Dictionary<int, int>> GetRemaining(
            IEnumerable<int> productIds,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Sets IsInStock from the remaining quantity ("always available"
        /// products are always in stock). Returns true if any product changed.
        /// </summary>
        Task<bool> RefreshStockStatus(
            IEnumerable<int> productIds,
            CancellationToken cancellationToken = default);
    }
}
