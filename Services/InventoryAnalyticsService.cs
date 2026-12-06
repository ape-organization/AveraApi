using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using PharmacyAPI.Data;
using PharmacyAPI.Models.RequestsModels;
using PharmacyAPI.Services.Forecasting;
using PharmacyAPI.Services.Interfaces;

namespace PharmacyAPI.Services
{
    /// <summary>
    /// ABC/XYZ classification, demand forecasting, reorder suggestions
    /// and slow-moving stock.
    ///
    /// Demand = quantities in orders that are not cancelled.
    /// Remaining = received (stock transactions) - sold, same as StockService.
    /// Results are computed in memory from a few aggregate queries and
    /// cached for a few minutes.
    /// </summary>
    public class InventoryAnalyticsService : IInventoryAnalyticsService
    {
        private const int MaxHorizon = 26;

        // Products created before this have no real creation date.
        private static readonly DateTime MinValidDate = new(2000, 1, 1);

        private static readonly string[] MatrixClasses =
        {
            "AX", "AY", "AZ", "A-",
            "BX", "BY", "BZ", "B-",
            "CX", "CY", "CZ", "C-"
        };

        private readonly PharmacyDbContext _context;
        private readonly IMemoryCache _cache;
        private readonly InventoryAnalyticsOptions _options;

        public InventoryAnalyticsService(
            PharmacyDbContext context,
            IMemoryCache cache,
            IOptions<InventoryAnalyticsOptions> options)
        {
            _context = context;
            _cache = cache;
            _options = options.Value;
        }

        private int PeriodDays => Math.Max(_options.PeriodDays, 1);

        // =====================================================
        // CLASSIFICATION
        // =====================================================

        public async Task<ClassificationResultDto> GetClassification(
            AbcBasis basis = AbcBasis.Revenue,
            string? classFilter = null,
            CancellationToken cancellationToken = default)
        {
            var snapshot = await GetSnapshot(basis, cancellationToken);

            IEnumerable<ProductAnalysis> products = snapshot.Products;

            var filter = classFilter?.Trim().ToUpperInvariant();

            if (!string.IsNullOrEmpty(filter))
            {
                products = filter switch
                {
                    "A" or "B" or "C" => products.Where(p => p.Abc == filter),
                    "X" or "Y" or "Z" => products.Where(p => p.Xyz == filter),
                    _ => products.Where(p => p.Class == filter)
                };
            }

            return new ClassificationResultDto
            {
                Basis = basis,
                PeriodStart = snapshot.PeriodStart,
                PeriodEnd = snapshot.PeriodEnd,
                PeriodDays = PeriodDays,
                Items = products.Select(ToClassificationDto).ToList()
            };
        }

        public async Task<ClassificationMatrixDto> GetMatrix(
            AbcBasis basis = AbcBasis.Revenue,
            CancellationToken cancellationToken = default)
        {
            var snapshot = await GetSnapshot(basis, cancellationToken);

            var totalRevenue = snapshot.Products.Sum(p => p.Revenue);
            var byClass = snapshot.Products.ToLookup(p => p.Class);

            return new ClassificationMatrixDto
            {
                Basis = basis,
                PeriodStart = snapshot.PeriodStart,
                PeriodEnd = snapshot.PeriodEnd,
                TotalRevenue = totalRevenue,
                Cells = MatrixClasses
                    .Select(c =>
                    {
                        var revenue = byClass[c].Sum(p => p.Revenue);

                        return new ClassificationCellDto
                        {
                            Class = c,
                            ProductCount = byClass[c].Count(),
                            Revenue = revenue,
                            ShareOfRevenue = totalRevenue > 0
                                ? Math.Round((double)(revenue / totalRevenue), 4)
                                : 0
                        };
                    })
                    .ToList()
            };
        }

        // =====================================================
        // FORECAST & REORDER
        // Service levels follow the revenue-based ABC class.
        // =====================================================

        public async Task<ProductForecastDto?> GetForecast(
            int productId,
            int horizon = 4,
            CancellationToken cancellationToken = default)
        {
            var snapshot = await GetSnapshot(AbcBasis.Revenue, cancellationToken);

            var product = snapshot.Products.FirstOrDefault(p => p.ProductId == productId);

            return product == null
                ? null
                : ToForecastDto(product, snapshot.PeriodEnd, Math.Clamp(horizon, 1, MaxHorizon));
        }

        public async Task<List<ProductForecastDto>> GetReorderSuggestions(
            CancellationToken cancellationToken = default)
        {
            var snapshot = await GetSnapshot(AbcBasis.Revenue, cancellationToken);

            return snapshot.Products
                .Where(p => p.NeedsReorder)
                .OrderBy(p => p.Abc)
                .ThenBy(p => p.Xyz ?? "~")
                .ThenBy(p => p.DaysOfCover ?? double.MaxValue)
                .Select(p => ToForecastDto(p, snapshot.PeriodEnd, 4))
                .ToList();
        }

        // =====================================================
        // SLOW MOVING STOCK
        //
        // The held stock is idle since the later of the last sale and
        // the first receipt: stock that arrived after the last sale has
        // not sold even once since it came in.
        // =====================================================

        public async Task<List<SlowMovingProductDto>> GetSlowMoving(
            int? idleDays = null,
            CancellationToken cancellationToken = default)
        {
            var snapshot = await GetSnapshot(AbcBasis.Revenue, cancellationToken);

            var threshold = Math.Max(idleDays ?? _options.SlowMovingDays, 1);
            var result = new List<SlowMovingProductDto>();

            foreach (var p in snapshot.Products.Where(p => p.Remaining > 0))
            {
                var firstReceipt = p.FirstReceiptDate ?? p.ActiveSince;

                var idleSince = p.LastSaleDate > firstReceipt
                    ? p.LastSaleDate.Value
                    : firstReceipt;

                var daysIdle = (int)(snapshot.PeriodEnd - idleSince).TotalDays;

                string reason;
                decimal discountTier;

                if (daysIdle >= threshold && p.TotalSold == 0)
                {
                    reason = "NeverSold";
                    discountTier = 25;
                }
                else if (daysIdle >= threshold)
                {
                    reason = "NoRecentSales";
                    discountTier = daysIdle >= threshold * 2 ? 25 : 15;
                }
                else if (p.DaysOfCover > _options.OverstockCoverDays)
                {
                    reason = "Overstock";
                    discountTier = 10;
                }
                else
                {
                    continue;
                }

                // Never suggest selling below cost.
                decimal? maxDiscount = p.Price > 0 && p.CostPrice > 0
                    ? Math.Max(Math.Floor((p.Price - p.CostPrice) / p.Price * 100), 0)
                    : null;

                result.Add(new SlowMovingProductDto
                {
                    ProductId = p.ProductId,
                    NameEn = p.NameEn,
                    NameAr = p.NameAr,
                    ImageUrl = p.ImageUrl,
                    BrandName = p.BrandName,
                    Class = p.Class,
                    Remaining = p.Remaining,
                    Price = p.Price,
                    CostPrice = p.CostPrice,
                    CurrentDiscountPercentage = p.DiscountPercentage,
                    StockValueAtCost = p.Remaining * p.CostPrice,
                    StockValueAtPrice = p.Remaining * p.Price,
                    LastSaleDate = p.LastSaleDate,
                    FirstReceiptDate = p.FirstReceiptDate,
                    DaysIdle = daysIdle,
                    DaysOfCover = p.DaysOfCover,
                    Reason = reason,
                    MaxDiscountWithoutLoss = maxDiscount,
                    SuggestedDiscountPercentage = Math.Min(discountTier, maxDiscount ?? discountTier)
                });
            }

            return result
                .OrderByDescending(x => x.StockValueAtCost)
                .ThenByDescending(x => x.DaysIdle)
                .ToList();
        }

        // =====================================================
        // SNAPSHOT
        // =====================================================

        private async Task<Snapshot> GetSnapshot(
            AbcBasis basis,
            CancellationToken cancellationToken)
        {
            var key = $"inventory-analytics:{basis}";

            if (_cache.TryGetValue(key, out Snapshot? cached) && cached != null)
                return cached;

            var snapshot = await BuildSnapshot(basis, cancellationToken);

            // CacheMinutes = 0 means "always fresh"; a zero expiration
            // would make IMemoryCache throw.
            if (_options.CacheMinutes > 0)
                _cache.Set(key, snapshot, TimeSpan.FromMinutes(_options.CacheMinutes));

            return snapshot;
        }

        private async Task<Snapshot> BuildSnapshot(
            AbcBasis basis,
            CancellationToken cancellationToken)
        {
            var periodEnd = DateTime.UtcNow;
            var periodStart = periodEnd.AddDays(-Math.Max(_options.LookbackDays, PeriodDays));

            var products = await _context.Products
                .AsNoTracking()
                .Where(p => !p.IsDeleted)
                .Select(p => new
                {
                    p.Id,
                    p.NameEn,
                    p.NameAr,
                    p.ImageUrl,
                    BrandName = p.Brand != null ? p.Brand.NameEn : null,
                    p.Price,
                    p.ActualPrice,
                    p.DiscountPercentage,
                    p.CreatedAt
                })
                .ToListAsync(cancellationToken);

            var saleLines = _context.OrderItems
                .AsNoTracking()
                .Where(i => i.Order.Status != OrderStatus.Cancelled)
                .Select(i => new
                {
                    i.ProductId,
                    i.Quantity,
                    i.UnitPrice,
                    i.ActualPrice,
                    i.Order.OrderDate
                });

            var dailySales = (await saleLines
                .Where(i => i.OrderDate >= periodStart)
                .GroupBy(i => new { i.ProductId, Day = i.OrderDate.Date })
                .Select(g => new
                {
                    g.Key.ProductId,
                    g.Key.Day,
                    Quantity = g.Sum(i => i.Quantity),
                    Revenue = g.Sum(i => i.Quantity * i.UnitPrice),
                    Profit = g.Sum(i => i.Quantity * (i.UnitPrice - i.ActualPrice))
                })
                .ToListAsync(cancellationToken))
                .ToLookup(x => x.ProductId);

            var salesTotals = await saleLines
                .GroupBy(i => i.ProductId)
                .Select(g => new
                {
                    ProductId = g.Key,
                    Sold = g.Sum(i => i.Quantity),
                    FirstSale = g.Min(i => i.OrderDate),
                    LastSale = g.Max(i => i.OrderDate)
                })
                .ToDictionaryAsync(x => x.ProductId, cancellationToken);

            var receipts = await _context.StockTransactionItems
                .AsNoTracking()
                .Select(i => new
                {
                    i.ProductId,
                    i.Quantity,
                    i.StockTransaction.TransactionDate
                })
                .GroupBy(i => i.ProductId)
                .Select(g => new
                {
                    ProductId = g.Key,
                    Received = g.Sum(i => i.Quantity),
                    FirstReceipt = g.Min(i => i.TransactionDate),
                    LastReceipt = g.Max(i => i.TransactionDate)
                })
                .ToDictionaryAsync(x => x.ProductId, cancellationToken);

            var analyses = new List<ProductAnalysis>(products.Count);

            foreach (var p in products)
            {
                salesTotals.TryGetValue(p.Id, out var sales);
                receipts.TryGetValue(p.Id, out var receipt);

                // A product only has history from the moment it existed,
                // otherwise a new product looks like months of zero demand.
                var activeSince = new[]
                    {
                        p.CreatedAt > MinValidDate ? p.CreatedAt : (DateTime?)null,
                        sales?.FirstSale,
                        receipt?.FirstReceipt
                    }
                    .Where(d => d.HasValue)
                    .Select(d => d!.Value)
                    .DefaultIfEmpty(periodStart)
                    .Min();

                if (activeSince < periodStart)
                    activeSince = periodStart;

                var periods = Math.Max(
                    1,
                    (int)Math.Ceiling((periodEnd - activeSince).TotalDays / PeriodDays));

                // Periods end at "now", so the newest period is complete.
                // Periods without sales stay 0, which XYZ relies on.
                var series = new double[periods];
                decimal revenue = 0, profit = 0;
                var quantity = 0;

                foreach (var day in dailySales[p.Id])
                {
                    var age = (int)((periodEnd - day.Day).TotalDays / PeriodDays);
                    var index = Math.Clamp(periods - 1 - age, 0, periods - 1);

                    series[index] += day.Quantity;
                    revenue += day.Revenue;
                    profit += day.Profit;
                    quantity += day.Quantity;
                }

                var analysis = new ProductAnalysis
                {
                    ProductId = p.Id,
                    NameEn = p.NameEn,
                    NameAr = p.NameAr,
                    ImageUrl = p.ImageUrl,
                    BrandName = p.BrandName,
                    Price = p.Price,
                    CostPrice = p.ActualPrice,
                    DiscountPercentage = p.DiscountPercentage,
                    ActiveSince = activeSince,
                    Series = series,
                    Revenue = revenue,
                    Profit = profit,
                    QuantitySold = quantity,
                    TotalSold = sales?.Sold ?? 0,
                    Remaining = (receipt?.Received ?? 0) - (sales?.Sold ?? 0),
                    LastSaleDate = sales?.LastSale,
                    FirstReceiptDate = receipt?.FirstReceipt,
                    LastReceiptDate = receipt?.LastReceipt
                };

                ClassifyXyz(analysis);
                analyses.Add(analysis);
            }

            ClassifyAbc(analyses, basis);

            foreach (var analysis in analyses)
                PlanReplenishment(analysis);

            return new Snapshot
            {
                PeriodStart = periodStart,
                PeriodEnd = periodEnd,
                Products = analyses
                    .OrderBy(a => a.Abc)
                    .ThenBy(a => a.Xyz ?? "~")
                    .ThenByDescending(a => a.Share)
                    .ToList()
            };
        }

        // =====================================================
        // ABC
        // Ranked by the chosen value; a product is A while the share
        // before it is under the A threshold, so the product that
        // crosses 80% is still A.
        // =====================================================

        private void ClassifyAbc(List<ProductAnalysis> analyses, AbcBasis basis)
        {
            decimal Value(ProductAnalysis a) => basis switch
            {
                AbcBasis.Profit => a.Profit,
                AbcBasis.Quantity => a.QuantitySold,
                _ => a.Revenue
            };

            var total = analyses.Sum(a => Math.Max(Value(a), 0));
            var cumulative = 0d;

            foreach (var a in analyses
                .OrderByDescending(Value)
                .ThenBy(a => a.ProductId))
            {
                var value = Value(a);

                if (total <= 0 || value <= 0)
                {
                    a.Abc = "C";
                    a.CumulativeShare = Math.Round(cumulative, 4);
                    continue;
                }

                var share = (double)(value / total);

                a.Abc = cumulative < _options.AThreshold ? "A"
                      : cumulative < _options.BThreshold ? "B"
                      : "C";

                cumulative += share;

                a.Share = Math.Round(share, 4);
                a.CumulativeShare = Math.Round(cumulative, 4);
            }
        }

        // =====================================================
        // XYZ
        // =====================================================

        private void ClassifyXyz(ProductAnalysis a)
        {
            a.AverageDemand = DemandMath.Mean(a.Series);
            a.StdDev = DemandMath.StdDev(a.Series);
            a.CoefficientOfVariation = DemandMath.CoefficientOfVariation(a.Series);

            if (a.QuantitySold <= 0)
            {
                a.DemandPattern = "NoDemand";
                return;
            }

            if (a.Series.Length < _options.MinHistoryPeriods)
            {
                a.DemandPattern = "InsufficientHistory";
                return;
            }

            var cv = a.CoefficientOfVariation ?? 0;

            (a.Xyz, a.DemandPattern) =
                cv < _options.XThreshold ? ("X", "Stable")
              : cv < _options.YThreshold ? ("Y", "Variable")
              : ("Z", "Erratic");
        }

        // =====================================================
        // FORECAST + SAFETY STOCK + REORDER POINT
        //
        //   safety stock  = z * sigma * sqrt(lead time)
        //   reorder point = demand during lead time + safety stock
        //   order up to   = demand during (lead time + review) + safety stock
        // =====================================================

        private void PlanReplenishment(ProductAnalysis a)
        {
            (a.Method, a.ForecastPerPeriod) = a.DemandPattern switch
            {
                "NoDemand" => ("None", 0d),
                "Stable" => ("SES", DemandMath.SimpleExponentialSmoothing(a.Series)),
                "Variable" => ("Holt", DemandMath.Holt(a.Series, 1)[0]),
                // Erratic, or too short to tell: Croston handles the zeros.
                _ => ("Croston", DemandMath.Croston(a.Series))
            };

            a.ServiceLevel = a.Abc switch
            {
                "A" => _options.ServiceLevelA,
                "B" => _options.ServiceLevelB,
                _ => _options.ServiceLevelC
            };

            var leadTime = (double)_options.LeadTimeDays / PeriodDays;
            var review = (double)_options.ReviewPeriodDays / PeriodDays;

            var safetyStock = a.ForecastPerPeriod > 0
                ? DemandMath.ZScore(a.ServiceLevel) * a.StdDev * Math.Sqrt(leadTime)
                : 0;

            var reorderPoint = a.ForecastPerPeriod * leadTime + safetyStock;
            var orderUpTo = a.ForecastPerPeriod * (leadTime + review) + safetyStock;
            var onHand = Math.Max(a.Remaining, 0);

            a.SafetyStock = (int)Math.Ceiling(safetyStock);
            a.ReorderPoint = (int)Math.Ceiling(reorderPoint);
            a.NeedsReorder = a.ForecastPerPeriod > 0 && a.Remaining <= a.ReorderPoint;
            a.SuggestedOrderQuantity = a.NeedsReorder
                ? (int)Math.Max(Math.Ceiling(orderUpTo - onHand), 0)
                : 0;

            a.DaysOfCover = a.ForecastPerPeriod > 0
                ? Math.Round(onHand / (a.ForecastPerPeriod / PeriodDays), 1)
                : null;
        }

        // =====================================================
        // MAPPING
        // =====================================================

        private ProductClassificationDto ToClassificationDto(ProductAnalysis a) => new()
        {
            ProductId = a.ProductId,
            NameEn = a.NameEn,
            NameAr = a.NameAr,
            ImageUrl = a.ImageUrl,
            BrandName = a.BrandName,
            Abc = a.Abc,
            Xyz = a.Xyz,
            Class = a.Class,
            DemandPattern = a.DemandPattern,
            Revenue = a.Revenue,
            Profit = a.Profit,
            QuantitySold = a.QuantitySold,
            Share = a.Share,
            CumulativeShare = a.CumulativeShare,
            HistoryPeriods = a.Series.Length,
            AverageDemandPerPeriod = Math.Round(a.AverageDemand, 2),
            CoefficientOfVariation = a.CoefficientOfVariation is { } cv ? Math.Round(cv, 2) : null,
            Remaining = a.Remaining,
            LastSaleDate = a.LastSaleDate,
            LastReceiptDate = a.LastReceiptDate
        };

        private ProductForecastDto ToForecastDto(
            ProductAnalysis a,
            DateTime from,
            int horizon)
        {
            var points = a.Method == "Holt"
                ? DemandMath.Holt(a.Series, horizon)
                : Enumerable.Repeat(a.ForecastPerPeriod, horizon).ToArray();

            return new ProductForecastDto
            {
                ProductId = a.ProductId,
                NameEn = a.NameEn,
                NameAr = a.NameAr,
                ImageUrl = a.ImageUrl,
                Class = a.Class,
                DemandPattern = a.DemandPattern,
                Method = a.Method,
                PeriodDays = PeriodDays,
                ForecastPerPeriod = Math.Round(a.ForecastPerPeriod, 2),
                Forecast = points
                    .Select((quantity, i) => new ForecastPointDto
                    {
                        PeriodStart = from.AddDays(i * PeriodDays),
                        PeriodEnd = from.AddDays((i + 1) * PeriodDays),
                        Quantity = Math.Round(quantity, 2)
                    })
                    .ToList(),
                Remaining = a.Remaining,
                DaysOfCover = a.DaysOfCover,
                ServiceLevel = a.ServiceLevel,
                SafetyStock = a.SafetyStock,
                ReorderPoint = a.ReorderPoint,
                NeedsReorder = a.NeedsReorder,
                SuggestedOrderQuantity = a.SuggestedOrderQuantity
            };
        }

        private sealed class Snapshot
        {
            public DateTime PeriodStart { get; init; }
            public DateTime PeriodEnd { get; init; }
            public List<ProductAnalysis> Products { get; init; } = new();
        }

        private sealed class ProductAnalysis
        {
            public int ProductId { get; init; }
            public string NameEn { get; init; } = string.Empty;
            public string NameAr { get; init; } = string.Empty;
            public string? ImageUrl { get; init; }
            public string? BrandName { get; init; }
            public decimal Price { get; init; }
            public decimal CostPrice { get; init; }
            public decimal DiscountPercentage { get; init; }
            public DateTime ActiveSince { get; init; }

            /// <summary>Quantity sold per period, oldest first.</summary>
            public double[] Series { get; init; } = Array.Empty<double>();

            // Within the lookback window.
            public decimal Revenue { get; init; }
            public decimal Profit { get; init; }
            public int QuantitySold { get; init; }

            // All time.
            public int TotalSold { get; init; }
            public int Remaining { get; init; }
            public DateTime? LastSaleDate { get; init; }
            public DateTime? FirstReceiptDate { get; init; }
            public DateTime? LastReceiptDate { get; init; }

            public string Abc { get; set; } = "C";
            public string? Xyz { get; set; }
            public string Class => $"{Abc}{Xyz ?? "-"}";
            public string DemandPattern { get; set; } = string.Empty;
            public double Share { get; set; }
            public double CumulativeShare { get; set; }
            public double AverageDemand { get; set; }
            public double StdDev { get; set; }
            public double? CoefficientOfVariation { get; set; }

            public string Method { get; set; } = string.Empty;
            public double ForecastPerPeriod { get; set; }
            public double ServiceLevel { get; set; }
            public int SafetyStock { get; set; }
            public int ReorderPoint { get; set; }
            public bool NeedsReorder { get; set; }
            public int SuggestedOrderQuantity { get; set; }
            public double? DaysOfCover { get; set; }
        }
    }
}
