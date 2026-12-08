using Microsoft.EntityFrameworkCore;
using PharmacyAPI.Data;
using PharmacyAPI.Models;
using PharmacyAPI.Models.RequestsModels;
using PharmacyAPI.Models.Responses;
using PharmacyAPI.Services.Interfaces;
using System.Linq.Expressions;

namespace PharmacyAPI.Services
{
    public class StockService : IStockService
    {
        private const int MaxPageSize = 100;

        private readonly PharmacyDbContext _context;
        private readonly ICatalogCache _cache;

        public StockService(
            PharmacyDbContext context,
            ICatalogCache cache)
        {
            _context = context;
            _cache = cache;
        }

        // =====================================================
        // RECEIVE STOCK
        // =====================================================

        public async Task<StockTransactionDto> ReceiveStock(
            CreateStockTransactionDto dto,
            CancellationToken cancellationToken = default)
        {
            ValidateReceiveRequest(dto);

            // Combine duplicate products into a single line.
            var requestedItems = dto.Items
                .GroupBy(x => x.ProductId)
                .Select(g => new
                {
                    ProductId = g.Key,
                    Quantity = g.Sum(x => x.Quantity),
                    UnitCost = g.Select(x => x.UnitCost).LastOrDefault(c => c.HasValue)
                })
                .ToList();

            var productIds = requestedItems
                .Select(x => x.ProductId)
                .ToList();

            await using var dbTransaction =
                await _context.Database.BeginTransactionAsync(cancellationToken);

            await LockProducts(productIds, cancellationToken);

            var existingIds = await _context.Products
                .AsNoTracking()
                .Where(p => productIds.Contains(p.Id) && !p.IsDeleted)
                .Select(p => p.Id)
                .ToListAsync(cancellationToken);

            var missingProductId = productIds
                .FirstOrDefault(id => !existingIds.Contains(id));

            if (missingProductId != 0)
            {
                throw new KeyNotFoundException(
                    $"المنتج {missingProductId} غير موجود.");
            }

            var transaction = new StockTransaction
            {
                TransactionDate = DateTime.UtcNow,
                SupplierName = NormalizeOptional(dto.SupplierName),
                Notes = NormalizeOptional(dto.Notes),
                PaidFromCash = dto.PaidFromCash,
                Items = requestedItems
                    .Select(x => new StockTransactionItem
                    {
                        ProductId = x.ProductId,
                        Quantity = x.Quantity,
                        UnitCost = x.UnitCost
                    })
                    .ToList()
            };

            _context.StockTransactions.Add(transaction);

            await _context.SaveChangesAsync(cancellationToken);

            var stockStatusChanged = await RefreshStockStatus(
                productIds,
                cancellationToken);

            await dbTransaction.CommitAsync(cancellationToken);

            if (stockStatusChanged)
                _cache.Invalidate();

            return (await GetTransaction(transaction.Id, cancellationToken))!;
        }

        private static void ValidateReceiveRequest(CreateStockTransactionDto dto)
        {
            if (dto.Items == null || dto.Items.Count == 0)
            {
                throw new InvalidOperationException(
                    "الاستلام يجب ان يحتوي علي الاقل علي منتج واحد.");
            }

            foreach (var item in dto.Items)
            {
                if (item.ProductId <= 0)
                    throw new InvalidOperationException("منتج غير متوفر.");

                if (item.Quantity <= 0)
                    throw new InvalidOperationException(
                        "الكميه يجب ان تكون اكبر من الصفر.");

                if (item.UnitCost < 0)
                    throw new InvalidOperationException(
                        "سعر التكلفه غير صحيح.");
            }
        }

        // =====================================================
        // GET TRANSACTIONS
        // =====================================================

        public async Task<PagedResponse<StockTransactionDto>> GetTransactions(
            int page = 1,
            int pageSize = 50,
            CancellationToken cancellationToken = default)
        {
            page = Math.Max(page, 1);
            pageSize = Math.Clamp(pageSize, 1, MaxPageSize);

            // Fetch one extra row to know whether another page exists.
            var items = await _context.StockTransactions
                .AsNoTracking()
                .OrderByDescending(t => t.TransactionDate)
                .ThenByDescending(t => t.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize + 1)
                .Select(TransactionProjection)
                .ToListAsync(cancellationToken);

            var hasMore = items.Count > pageSize;

            if (hasMore)
                items.RemoveAt(items.Count - 1);

            return new PagedResponse<StockTransactionDto>
            {
                Items = items,
                Page = page,
                PageSize = pageSize,
                HasMore = hasMore
            };
        }

        public Task<StockTransactionDto?> GetTransaction(
            int id,
            CancellationToken cancellationToken = default)
        {
            return _context.StockTransactions
                .AsNoTracking()
                .Where(t => t.Id == id)
                .Select(TransactionProjection)
                .FirstOrDefaultAsync(cancellationToken);
        }

        // Fixes a receipt recorded with the wrong payment flag
        // (e.g. opening stock that was counted as a cash purchase).
        public async Task<bool> SetPaidFromCash(
            int id,
            bool paidFromCash,
            CancellationToken cancellationToken = default)
        {
            var updated = await _context.StockTransactions
                .Where(t => t.Id == id)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(t => t.PaidFromCash, paidFromCash),
                    cancellationToken);

            return updated > 0;
        }

        // =====================================================
        // REMAINING STOCK
        //
        // Remaining = received - sold, where sold counts every
        // order that is not cancelled. Computed in SQL, so it
        // stays correct when an order is cancelled or restored.
        // =====================================================

        public Task<List<ProductStockDto>> GetRemainingStock(
            int? productId = null,
            CancellationToken cancellationToken = default)
        {
            var products = _context.Products
                .AsNoTracking()
                .Where(p => !p.IsDeleted);

            if (productId.HasValue)
                products = products.Where(p => p.Id == productId.Value);

            return SelectStock(products)
                .OrderBy(x => x.NameEn)
                .Select(x => new ProductStockDto
                {
                    ProductId = x.Id,
                    NameEn = x.NameEn,
                    NameAr = x.NameAr,
                    ImageUrl = x.ImageUrl,
                    AlwaysAvailable = x.AlwaysAvailable,
                    Received = x.Received,
                    Sold = x.Sold,
                    Remaining = x.Received - x.Sold
                })
                .ToListAsync(cancellationToken);
        }

        public async Task LockProducts(
            IEnumerable<int> productIds,
            CancellationToken cancellationToken = default)
        {
            // Ascending order, so two transactions never wait on each other.
            foreach (var id in productIds.Distinct().Order())
            {
                await _context.Database.ExecuteSqlAsync(
                    $"SELECT 1 FROM Products WITH (UPDLOCK, HOLDLOCK) WHERE Id = {id}",
                    cancellationToken);
            }
        }

        public Task<Dictionary<int, int>> GetRemaining(
            IEnumerable<int> productIds,
            CancellationToken cancellationToken = default)
        {
            var ids = productIds.Distinct().ToList();

            return SelectStock(_context.Products.Where(p => ids.Contains(p.Id)))
                .ToDictionaryAsync(
                    x => x.Id,
                    x => x.Received - x.Sold,
                    cancellationToken);
        }

        public async Task<bool> RefreshStockStatus(
            IEnumerable<int> productIds,
            CancellationToken cancellationToken = default)
        {
            var remaining = await GetRemaining(productIds, cancellationToken);

            var allIds = remaining.Keys.ToList();

            var inStockIds = remaining
                .Where(x => x.Value > 0)
                .Select(x => x.Key)
                .ToList();

            var outOfStockIds = remaining
                .Where(x => x.Value <= 0)
                .Select(x => x.Key)
                .ToList();

            // IsInStock = IsAvailable && (AlwaysAvailable || remaining > 0)
            // Only touch rows whose flag actually changes.
            var changed = await _context.Products
                .Where(p =>
                    allIds.Contains(p.Id) &&
                    p.IsAvailable &&
                    (p.AlwaysAvailable || inStockIds.Contains(p.Id)) &&
                    !p.IsInStock)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(p => p.IsInStock, true),
                    cancellationToken);

            changed += await _context.Products
                .Where(p =>
                    allIds.Contains(p.Id) &&
                    (!p.IsAvailable ||
                     (!p.AlwaysAvailable && outOfStockIds.Contains(p.Id))) &&
                    p.IsInStock)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(p => p.IsInStock, false),
                    cancellationToken);

            return changed > 0;
        }

        // =====================================================
        // HELPERS
        // =====================================================

        private IQueryable<ProductStockRow> SelectStock(IQueryable<Product> products) =>
            products
                .AsNoTracking()
                .Select(p => new ProductStockRow
                {
                    Id = p.Id,
                    NameEn = p.NameEn,
                    NameAr = p.NameAr,
                    ImageUrl = p.ImageUrl,
                    AlwaysAvailable = p.AlwaysAvailable,
                    Received = _context.StockTransactionItems
                        .Where(i => i.ProductId == p.Id)
                        .Sum(i => (int?)i.Quantity) ?? 0,
                    Sold = p.OrderItems
                        .Where(i => i.Order.Status != OrderStatus.Cancelled)
                        .Sum(i => (int?)i.Quantity) ?? 0
                });

        private sealed class ProductStockRow
        {
            public int Id { get; init; }
            public string NameEn { get; init; } = string.Empty;
            public string NameAr { get; init; } = string.Empty;
            public string? ImageUrl { get; init; }
            public bool AlwaysAvailable { get; init; }
            public int Received { get; init; }
            public int Sold { get; init; }
        }

        private static string? NormalizeOptional(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static readonly Expression<Func<StockTransaction, StockTransactionDto>> TransactionProjection =
            t => new StockTransactionDto
            {
                Id = t.Id,
                TransactionDate = t.TransactionDate,
                SupplierName = t.SupplierName,
                Notes = t.Notes,
                PaidFromCash = t.PaidFromCash,
                TotalCost = t.Items.Sum(i =>
                    (decimal?)(i.Quantity * (i.UnitCost ?? i.Product.ActualPrice))) ?? 0m,
                Items = t.Items
                    .Select(i => new StockTransactionItemDto
                    {
                        Id = i.Id,
                        ProductId = i.ProductId,
                        ProductName = i.Product.NameEn,
                        Quantity = i.Quantity,
                        UnitCost = i.UnitCost
                    })
                    .ToList()
            };
    }
}
