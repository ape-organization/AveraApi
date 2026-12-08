using Microsoft.EntityFrameworkCore;
using PharmacyAPI.Data;
using PharmacyAPI.Models;
using PharmacyAPI.Models.RequestsModels;
using PharmacyAPI.Models.Responses;
using PharmacyAPI.Services.Interfaces;
using System.Linq.Expressions;

namespace PharmacyAPI.Services
{
    /// <summary>
    /// Money view of the business. Nothing is stored as a balance;
    /// everything is recalculated from orders, stock receipts,
    /// expenses and manual cash movements:
    ///
    ///   Cash on hand = manual cash movements (opening balance,
    ///                  deposits, withdrawals, adjustments)
    ///                + collected orders
    ///                - stock receipts paid from cash
    ///                - expenses
    ///
    ///   Inventory value = remaining quantity x cost price (ActualPrice),
    ///                     the same cost the inventory analytics use.
    /// </summary>
    public class FinanceService : IFinanceService
    {
        private const int MaxPageSize = 100;
        private const int MaxHistoryMonths = 36;
        private const int TopProductsCount = 5;

        private readonly PharmacyDbContext _context;
        private readonly BusinessClock _clock;
        private readonly List<OrderStatus> _collectedStatuses;

        public FinanceService(
            PharmacyDbContext context,
            BusinessClock clock,
            IConfiguration configuration)
        {
            _context = context;
            _clock = clock;

            // Which statuses count as revenue. By default an order
            // counts once it's confirmed and keeps counting after that.
            _collectedStatuses = (configuration
                    .GetSection("Finance:CollectedStatuses")
                    .Get<string[]>() ??
                    [
                        nameof(OrderStatus.Confirmed),
                        nameof(OrderStatus.Processing),
                        nameof(OrderStatus.Shipped),
                        nameof(OrderStatus.Delivered)
                    ])
                .Select(s => Enum.TryParse<OrderStatus>(s, true, out var status)
                    ? status
                    : throw new InvalidOperationException(
                        $"Finance:CollectedStatuses has an unknown status \"{s}\"."))
                .Where(s => s != OrderStatus.Cancelled)
                .Distinct()
                .ToList();
        }

        // =====================================================
        // SUMMARY: CASH + RECEIVABLES + INVENTORY
        // =====================================================

        public async Task<FinanceSummaryDto> GetSummary(
            CancellationToken cancellationToken = default)
        {
            // DbContext isn't thread-safe, so the queries run one after another.
            var movements = await _context.CashMovements
                .AsNoTracking()
                .GroupBy(x => x.Type)
                .Select(g => new { Type = g.Key, Amount = g.Sum(x => x.Amount) })
                .ToDictionaryAsync(x => x.Type, x => x.Amount, cancellationToken);

            var ordersByStatus = await _context.Orders
                .AsNoTracking()
                .Where(o => o.Status != OrderStatus.Cancelled)
                .GroupBy(o => o.Status)
                .Select(g => new
                {
                    Status = g.Key,
                    Orders = g.Count(),
                    Amount = g.Sum(o => o.TotalAmount)
                })
                .ToListAsync(cancellationToken);

            var stockPurchases = await PurchaseCosts(
                _context.StockTransactions.AsNoTracking())
                .SumAsync(cancellationToken);

            var expenses = await _context.Expenses
                .AsNoTracking()
                .SumAsync(x => x.Amount, cancellationToken);

            var inventory = await GetInventoryValue(cancellationToken);

            var collected = ordersByStatus
                .Where(x => _collectedStatuses.Contains(x.Status))
                .ToList();

            var pending = ordersByStatus
                .Where(x => !_collectedStatuses.Contains(x.Status))
                .OrderBy(x => x.Status)
                .ToList();

            var cash = new CashBreakdownDto
            {
                OpeningBalance = movements.GetValueOrDefault(CashMovementType.OpeningBalance),
                Deposits = movements.GetValueOrDefault(CashMovementType.Deposit),
                Withdrawals = -movements.GetValueOrDefault(CashMovementType.Withdrawal),
                Adjustments = movements.GetValueOrDefault(CashMovementType.Adjustment),
                CollectedSales = RoundMoney(collected.Sum(x => x.Amount)),
                CollectedOrders = collected.Sum(x => x.Orders),
                StockPurchases = RoundMoney(stockPurchases),
                Expenses = RoundMoney(expenses)
            };

            var cashOnHand = RoundMoney(
                cash.OpeningBalance
                + cash.Deposits
                - cash.Withdrawals
                + cash.Adjustments
                + cash.CollectedSales
                - cash.StockPurchases
                - cash.Expenses);

            var pendingCollection = new ReceivablesDto
            {
                Orders = pending.Sum(x => x.Orders),
                Amount = RoundMoney(pending.Sum(x => x.Amount)),
                ByStatus = pending
                    .Select(x => new StatusAmountDto
                    {
                        Status = x.Status.ToString(),
                        Orders = x.Orders,
                        Amount = RoundMoney(x.Amount)
                    })
                    .ToList()
            };

            return new FinanceSummaryDto
            {
                CashOnHand = cashOnHand,
                Cash = cash,
                PendingCollection = pendingCollection,
                Inventory = inventory.Totals,
                TotalAssets = RoundMoney(
                    cashOnHand + pendingCollection.Amount + inventory.Totals.ValueAtCost),
                TotalAssetsAtSellingPrice = RoundMoney(
                    cashOnHand + pendingCollection.Amount + inventory.Totals.ValueAtSellingPrice),
                CollectedStatuses = _collectedStatuses
                    .Select(s => s.ToString())
                    .ToList(),
                CalculatedAt = DateTime.UtcNow
            };
        }

        // =====================================================
        // INVENTORY VALUE
        // =====================================================

        public async Task<InventoryValueDto> GetInventoryValue(
            CancellationToken cancellationToken = default)
        {
            // Remaining = received - sold (not cancelled), same as StockService.
            var rows = await _context.Products
                .AsNoTracking()
                .Where(p => !p.IsDeleted)
                .Select(p => new
                {
                    p.Id,
                    p.NameEn,
                    p.NameAr,
                    p.ImageUrl,
                    p.AlwaysAvailable,
                    p.ActualPrice,
                    p.Price,
                    p.DiscountPercentage,
                    Received = _context.StockTransactionItems
                        .Where(i => i.ProductId == p.Id)
                        .Sum(i => (int?)i.Quantity) ?? 0,
                    Sold = p.OrderItems
                        .Where(i => i.Order.Status != OrderStatus.Cancelled)
                        .Sum(i => (int?)i.Quantity) ?? 0
                })
                .ToListAsync(cancellationToken);

            var products = rows
                .Where(x => x.Received - x.Sold > 0)
                .Select(x =>
                {
                    var remaining = x.Received - x.Sold;
                    var sellingPrice = RoundMoney(
                        x.Price - (x.Price * x.DiscountPercentage / 100m));

                    return new ProductValueDto
                    {
                        ProductId = x.Id,
                        NameEn = x.NameEn,
                        NameAr = x.NameAr,
                        ImageUrl = x.ImageUrl,
                        AlwaysAvailable = x.AlwaysAvailable,
                        Remaining = remaining,
                        CostPrice = x.ActualPrice,
                        ListPrice = x.Price,
                        SellingPrice = sellingPrice,
                        ValueAtCost = RoundMoney(remaining * x.ActualPrice),
                        ValueAtSellingPrice = RoundMoney(remaining * sellingPrice)
                    };
                })
                .OrderByDescending(x => x.ValueAtCost)
                .ThenBy(x => x.NameEn)
                .ToList();

            var oversold = rows
                .Where(x => x.Received - x.Sold < 0)
                .ToList();

            var totals = new InventoryValueTotalsDto
            {
                ProductsInStock = products.Count,
                Units = products.Sum(x => x.Remaining),
                ValueAtCost = RoundMoney(products.Sum(x => x.ValueAtCost)),
                ValueAtPrice = RoundMoney(products.Sum(x => x.Remaining * x.ListPrice)),
                ValueAtSellingPrice = RoundMoney(products.Sum(x => x.ValueAtSellingPrice)),
                OversoldProducts = oversold.Count,
                OversoldUnits = oversold.Sum(x => x.Sold - x.Received)
            };

            totals.ExpectedProfit = RoundMoney(
                totals.ValueAtSellingPrice - totals.ValueAtCost);

            foreach (var product in products)
            {
                product.Percentage = totals.ValueAtCost > 0
                    ? Math.Round(product.ValueAtCost / totals.ValueAtCost * 100, 2)
                    : 0;
            }

            return new InventoryValueDto
            {
                Totals = totals,
                Products = products
            };
        }

        // =====================================================
        // MONTHLY PROFIT & LOSS
        // =====================================================

        public async Task<MonthlyReportDto> GetMonthlyReport(
            int? year = null,
            int? month = null,
            CancellationToken cancellationToken = default)
        {
            var (y, m) = ResolveMonth(year, month, 0);
            var (start, end) = _clock.MonthRange(y, m);

            var report = (await BuildReports(y, m, 1, cancellationToken))[0];

            report.ExpensesByCategory = await ExpenseService.SumByCategory(
                _context.Expenses
                    .AsNoTracking()
                    .Where(x => x.ExpenseDate >= start && x.ExpenseDate < end),
                cancellationToken);

            var topProducts = await _context.OrderItems
                .AsNoTracking()
                .Where(i =>
                    _collectedStatuses.Contains(i.Order.Status) &&
                    i.Order.OrderDate >= start &&
                    i.Order.OrderDate < end)
                .GroupBy(i => new { i.ProductId, i.Product.NameEn, i.Product.NameAr })
                .Select(g => new TopProductDto
                {
                    ProductId = g.Key.ProductId,
                    NameEn = g.Key.NameEn,
                    NameAr = g.Key.NameAr,
                    Quantity = g.Sum(i => i.Quantity),
                    Sales = g.Sum(i => i.UnitPrice * i.Quantity),
                    Profit = g.Sum(i => (i.UnitPrice - i.ActualPrice) * i.Quantity)
                })
                .OrderByDescending(x => x.Sales)
                .Take(TopProductsCount)
                .ToListAsync(cancellationToken);

            foreach (var product in topProducts)
            {
                product.Sales = RoundMoney(product.Sales);
                product.Profit = RoundMoney(product.Profit);
            }

            report.TopProducts = topProducts;

            return report;
        }

        public async Task<MonthlyComparisonDto> CompareMonth(
            int? year = null,
            int? month = null,
            CancellationToken cancellationToken = default)
        {
            // Defaults to last month: the last complete month.
            var (y, m) = ResolveMonth(year, month, -1);

            var previousDate = new DateTime(y, m, 1).AddMonths(-1);

            var current = await GetMonthlyReport(y, m, cancellationToken);
            var previous = await GetMonthlyReport(
                previousDate.Year,
                previousDate.Month,
                cancellationToken);

            return new MonthlyComparisonDto
            {
                Current = current,
                Previous = previous,
                ChangePercent = new MonthlyChangeDto
                {
                    Orders = Change(current.Orders, previous.Orders),
                    Sales = Change(current.Sales, previous.Sales),
                    GrossProfit = Change(current.GrossProfit, previous.GrossProfit),
                    Expenses = Change(current.Expenses, previous.Expenses),
                    NetProfit = Change(current.NetProfit, previous.NetProfit),
                    AverageOrderValue = Change(current.AverageOrderValue, previous.AverageOrderValue)
                }
            };
        }

        public Task<List<MonthlyReportDto>> GetMonthlyHistory(
            int months = 12,
            CancellationToken cancellationToken = default)
        {
            months = Math.Clamp(months, 1, MaxHistoryMonths);

            var (y, m) = _clock.RelativeMonth(-(months - 1));

            return BuildReports(y, m, months, cancellationToken);
        }

        /// <summary>
        /// Builds <paramref name="count"/> consecutive monthly reports.
        /// Rows are loaded once for the whole range and grouped by
        /// local month in memory, so the number of queries doesn't
        /// grow with the number of months.
        /// </summary>
        private async Task<List<MonthlyReportDto>> BuildReports(
            int year,
            int month,
            int count,
            CancellationToken cancellationToken)
        {
            var firstMonth = new DateTime(year, month, 1);
            var lastMonth = firstMonth.AddMonths(count - 1);

            var start = _clock.MonthRange(firstMonth.Year, firstMonth.Month).Start;
            var end = _clock.MonthRange(lastMonth.Year, lastMonth.Month).End;

            var orders = await _context.Orders
                .AsNoTracking()
                .Where(o => o.OrderDate >= start && o.OrderDate < end)
                .Select(o => new
                {
                    o.OrderDate,
                    o.Status,
                    o.TotalAmount,
                    Cost = o.Items.Sum(i => (decimal?)(i.ActualPrice * i.Quantity)) ?? 0m,
                    Units = o.Items.Sum(i => (int?)i.Quantity) ?? 0
                })
                .ToListAsync(cancellationToken);

            var expenses = await _context.Expenses
                .AsNoTracking()
                .Where(x => x.ExpenseDate >= start && x.ExpenseDate < end)
                .Select(x => new { x.ExpenseDate, x.Amount })
                .ToListAsync(cancellationToken);

            var purchases = await _context.StockTransactions
                .AsNoTracking()
                .Where(t => t.TransactionDate >= start && t.TransactionDate < end)
                .Where(t => t.PaidFromCash)
                .Select(t => new
                {
                    t.TransactionDate,
                    Total = t.Items.Sum(i =>
                        (decimal?)(i.Quantity * (i.UnitCost ?? i.Product.ActualPrice))) ?? 0m
                })
                .ToListAsync(cancellationToken);

            var newClients = await _context.Clients
                .AsNoTracking()
                .Where(c => c.CreatedAt >= start && c.CreatedAt < end)
                .Select(c => c.CreatedAt)
                .ToListAsync(cancellationToken);

            var reports = new List<MonthlyReportDto>(count);

            for (var i = 0; i < count; i++)
            {
                var date = firstMonth.AddMonths(i);

                bool InMonth(DateTime utc)
                {
                    var local = TimeZoneInfo.ConvertTimeFromUtc(
                        DateTime.SpecifyKind(utc, DateTimeKind.Utc),
                        _clock.TimeZone);

                    return local.Year == date.Year && local.Month == date.Month;
                }

                var monthOrders = orders.Where(o => InMonth(o.OrderDate)).ToList();
                // Only confirmed (collected) orders are revenue; pending ones aren't yet.
                var active = monthOrders.Where(o => _collectedStatuses.Contains(o.Status)).ToList();

                var sales = RoundMoney(active.Sum(o => o.TotalAmount));
                var costOfGoods = RoundMoney(active.Sum(o => o.Cost));
                var grossProfit = sales - costOfGoods;
                var monthExpenses = RoundMoney(expenses
                    .Where(x => InMonth(x.ExpenseDate))
                    .Sum(x => x.Amount));
                var netProfit = grossProfit - monthExpenses;

                reports.Add(new MonthlyReportDto
                {
                    Year = date.Year,
                    Month = date.Month,
                    Orders = active.Count,
                    CancelledOrders = monthOrders.Count(o => o.Status == OrderStatus.Cancelled),
                    UnitsSold = active.Sum(o => o.Units),
                    Sales = sales,
                    CostOfGoods = costOfGoods,
                    GrossProfit = grossProfit,
                    Expenses = monthExpenses,
                    NetProfit = netProfit,
                    NetMargin = sales > 0 ? Math.Round(netProfit / sales * 100, 1) : 0,
                    AverageOrderValue = active.Count > 0 ? RoundMoney(sales / active.Count) : 0,
                    StockPurchases = RoundMoney(purchases
                        .Where(x => InMonth(x.TransactionDate))
                        .Sum(x => x.Total)),
                    NewClients = newClients.Count(InMonth)
                });
            }

            return reports;
        }

        // =====================================================
        // CASH MOVEMENTS
        // =====================================================

        public async Task<CashMovementDto> AddCashMovement(
            CreateCashMovementDto dto,
            CancellationToken cancellationToken = default)
        {
            if (dto == null)
                throw new InvalidOperationException("البيانات غير متوفره.");

            if (!Enum.IsDefined(dto.Type))
                throw new InvalidOperationException("نوع الحركه غير صحيح.");

            if (dto.Amount == 0)
                throw new InvalidOperationException("المبلغ لا يمكن ان يكون صفر.");

            if (dto.Type != CashMovementType.Adjustment && dto.Amount < 0)
                throw new InvalidOperationException(
                    "المبلغ يجب ان يكون اكبر من الصفر (التسويه فقط ممكن تكون بالسالب).");

            if (dto.Notes?.Trim().Length > 500)
                throw new InvalidOperationException(
                    "الملاحظات يجب الا تزيد عن 500 حرف.");

            var amount = RoundMoney(dto.Amount);

            var movement = new CashMovement
            {
                Type = dto.Type,
                // Stored signed so totals are a plain SUM.
                Amount = dto.Type == CashMovementType.Withdrawal ? -amount : amount,
                Notes = string.IsNullOrWhiteSpace(dto.Notes) ? null : dto.Notes.Trim(),
                MovementDate = dto.MovementDate.HasValue
                    ? _clock.ToUtc(dto.MovementDate.Value)
                    : DateTime.UtcNow,
                CreatedAt = DateTime.UtcNow
            };

            _context.CashMovements.Add(movement);

            await _context.SaveChangesAsync(cancellationToken);

            return ToCashMovementDto(movement);
        }

        public async Task<PagedResponse<CashMovementDto>> GetCashMovements(
            int page = 1,
            int pageSize = 50,
            CancellationToken cancellationToken = default)
        {
            page = Math.Max(page, 1);
            pageSize = Math.Clamp(pageSize, 1, MaxPageSize);

            // Fetch one extra row to know whether another page exists.
            var items = await _context.CashMovements
                .AsNoTracking()
                .OrderByDescending(x => x.MovementDate)
                .ThenByDescending(x => x.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize + 1)
                .Select(CashMovementProjection)
                .ToListAsync(cancellationToken);

            var hasMore = items.Count > pageSize;

            if (hasMore)
                items.RemoveAt(items.Count - 1);

            return new PagedResponse<CashMovementDto>
            {
                Items = items,
                Page = page,
                PageSize = pageSize,
                HasMore = hasMore
            };
        }

        public async Task<bool> DeleteCashMovement(
            int id,
            CancellationToken cancellationToken = default)
        {
            var deleted = await _context.CashMovements
                .Where(x => x.Id == id)
                .ExecuteDeleteAsync(cancellationToken);

            return deleted > 0;
        }

        // =====================================================
        // HELPERS
        // =====================================================

        // Receipt cost: the receipt's unit cost, or the product's
        // cost price when the receipt didn't record one.
        private static IQueryable<decimal> PurchaseCosts(
            IQueryable<StockTransaction> transactions) =>
            transactions
                .Where(t => t.PaidFromCash)
                .SelectMany(t => t.Items)
                .Select(i => i.Quantity * (i.UnitCost ?? i.Product.ActualPrice));

        private (int Year, int Month) ResolveMonth(int? year, int? month, int defaultOffset)
        {
            if (year == null && month == null)
                return _clock.RelativeMonth(defaultOffset);

            var y = year ?? _clock.LocalNow.Year;
            var m = month ?? 1;

            if (y < 2000 || y > 2100 || m < 1 || m > 12)
                throw new InvalidOperationException("الشهر او السنه غير صحيح.");

            return (y, m);
        }

        private static decimal? Change(decimal current, decimal previous) =>
            previous == 0
                ? null
                : Math.Round((current - previous) / Math.Abs(previous) * 100, 1);

        private static decimal RoundMoney(decimal value) =>
            Math.Round(value, 2, MidpointRounding.AwayFromZero);

        private static readonly Expression<Func<CashMovement, CashMovementDto>> CashMovementProjection =
            x => new CashMovementDto
            {
                Id = x.Id,
                MovementDate = x.MovementDate,
                Type = x.Type.ToString(),
                Amount = x.Amount,
                Notes = x.Notes,
                CreatedAt = x.CreatedAt
            };

        private static readonly Func<CashMovement, CashMovementDto> ToCashMovementDto =
            CashMovementProjection.Compile();
    }
}
