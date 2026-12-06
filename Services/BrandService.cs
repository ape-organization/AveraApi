using Microsoft.EntityFrameworkCore;
using PharmacyAPI.Data;
using PharmacyAPI.Models;
using PharmacyAPI.Models.RequestsModels;
using PharmacyAPI.Services.Interfaces;

namespace PharmacyAPI.Services
{
    public class BrandService : IBrandService
    {
        private const string ImageFolder = "brands";

        private readonly PharmacyDbContext _context;
        private readonly IImageService _imageService;
        private readonly ICatalogCache _cache;

        public BrandService(
            IImageService imageService,
            PharmacyDbContext context,
            ICatalogCache cache)
        {
            _imageService = imageService;
            _context = context;
            _cache = cache;
        }


        // =====================================================
        // GET ALL BRANDS
        // =====================================================

        public Task<List<Brand>> GetBrands(
            CancellationToken cancellationToken = default)
        {
            return _cache.GetOrCreateAsync(
                "brands:all",
                ct => _context.Brand
                    .AsNoTracking()
                    .Where(b => !b.IsDeleted)
                    .ToListAsync(ct),
                cancellationToken);
        }


        // =====================================================
        // GET BRAND
        // =====================================================

        public async Task<Brand?> GetBrand(
            int id,
            CancellationToken cancellationToken = default)
        {
            return await _context.Brand
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    b =>
                        b.Id == id &&
                        !b.IsDeleted,
                    cancellationToken);
        }


        // =====================================================
        // CREATE BRAND
        // =====================================================

        public async Task<Brand> CreateBrand(
            BrandRequest request,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);

            var brand = new Brand
            {
                NameEn = request.NameEn?.Trim() ?? string.Empty,
                NameAr = request.NameAr?.Trim() ?? string.Empty,
                IsDeleted = false
            };

            if (request.Image is not null)
            {
                brand.ImageUrl = await _imageService.SaveImageAsync(
                    request.Image,
                    ImageFolder,
                    cancellationToken);
            }

            _context.Brand.Add(brand);

            try
            {
                await _context.SaveChangesAsync(cancellationToken);

                _cache.Invalidate();
            }
            catch
            {
                // Don't leave an orphan file behind if the insert failed.
                _imageService.DeleteImage(brand.ImageUrl);
                throw;
            }

            return brand;
        }


        // =====================================================
        // UPDATE BRAND
        // =====================================================

        public async Task<bool> UpdateBrand(
            int id,
            BrandRequest request,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);

            var brand = await _context.Brand
                .FirstOrDefaultAsync(
                    b =>
                        b.Id == id &&
                        !b.IsDeleted,
                    cancellationToken);

            if (brand is null)
                return false;

            brand.NameEn = request.NameEn?.Trim() ?? string.Empty;
            brand.NameAr = request.NameAr?.Trim() ?? string.Empty;

            string? oldImageUrl = null;

            if (request.Image is not null)
            {
                oldImageUrl = brand.ImageUrl;

                brand.ImageUrl = await _imageService.SaveImageAsync(
                    request.Image,
                    ImageFolder,
                    cancellationToken);
            }

            try
            {
                await _context.SaveChangesAsync(cancellationToken);

                _cache.Invalidate();
            }
            catch
            {
                // Database update failed: remove the newly saved image.
                if (request.Image is not null)
                    _imageService.DeleteImage(brand.ImageUrl);

                throw;
            }

            // Delete the old image only after the DB update succeeded.
            _imageService.DeleteImage(oldImageUrl);

            return true;
        }


        // =====================================================
        // BRAND DISCOUNT
        //
        // Sets the same discount on every active product of the
        // brand, all or nothing: if any product would be sold below
        // its cost price, nothing changes and those products are
        // returned. Each product keeps its own previous discount in
        // DiscountBeforeBrandDiscount, so removing the brand
        // discount puts every product back the way it was.
        // =====================================================

        public Task<BrandDiscountResultDto?> CheckBrandDiscount(
            int brandId,
            decimal percentage,
            CancellationToken cancellationToken = default)
        {
            return ApplyBrandDiscountCore(brandId, percentage, apply: false, cancellationToken);
        }

        public Task<BrandDiscountResultDto?> ApplyBrandDiscount(
            int brandId,
            decimal percentage,
            CancellationToken cancellationToken = default)
        {
            return ApplyBrandDiscountCore(brandId, percentage, apply: true, cancellationToken);
        }

        private async Task<BrandDiscountResultDto?> ApplyBrandDiscountCore(
            int brandId,
            decimal percentage,
            bool apply,
            CancellationToken cancellationToken)
        {
            if (percentage <= 0 || percentage > 100)
                throw new InvalidOperationException(
                    "نسبه الخصم يجب ان تكون اكبر من 0 واقل من او تساوي 100");

            percentage = Math.Round(percentage, 2, MidpointRounding.AwayFromZero);

            await using var transaction =
                await _context.Database.BeginTransactionAsync(cancellationToken);

            var brandExists = await _context.Brand
                .AnyAsync(b => b.Id == brandId && !b.IsDeleted, cancellationToken);

            if (!brandExists)
                return null;

            if (apply)
            {
                // Hold the brand's products until commit, so prices can't
                // change between the cost check and the update.
                await _context.Database.ExecuteSqlAsync(
                    $"SELECT 1 FROM Products WITH (UPDLOCK, HOLDLOCK) WHERE BrandId = {brandId}",
                    cancellationToken);
            }

            var products = await _context.Products
                .AsNoTracking()
                .Where(p => p.BrandId == brandId && !p.IsDeleted)
                .Select(p => new
                {
                    p.Id,
                    p.NameEn,
                    p.NameAr,
                    p.Price,
                    p.ActualPrice
                })
                .ToListAsync(cancellationToken);

            if (products.Count == 0)
                throw new InvalidOperationException(
                    "العلامه التجاريه مفيهاش منتجات");

            var lossProducts = products
                .Select(p =>
                {
                    var priceAfterDiscount = DiscountedPrice(p.Price, percentage);

                    return new BrandDiscountLossDto
                    {
                        ProductId = p.Id,
                        NameEn = p.NameEn,
                        NameAr = p.NameAr,
                        Price = p.Price,
                        CostPrice = p.ActualPrice,
                        PriceAfterDiscount = priceAfterDiscount,
                        LossPerUnit = p.ActualPrice - priceAfterDiscount,
                        MaxDiscountWithoutLoss = MaxDiscountWithoutLoss(p.Price, p.ActualPrice)
                    };
                })
                .Where(x => x.LossPerUnit > 0)
                .OrderByDescending(x => x.LossPerUnit)
                .ToList();

            var result = new BrandDiscountResultDto
            {
                BrandId = brandId,
                Percentage = percentage,
                ProductsCount = products.Count,
                MaxDiscountWithoutLoss = products.Min(p =>
                    MaxDiscountWithoutLoss(p.Price, p.ActualPrice)),
                LossProducts = lossProducts
            };

            if (lossProducts.Count > 0)
            {
                result.Message =
                    $"لا يمكن تطبيق الخصم: {lossProducts.Count} منتج هيتباع باقل من سعر الشراء. " +
                    $"اقصي خصم ينفع علي البراند كله {result.MaxDiscountWithoutLoss}%";

                return result;
            }

            if (!apply)
            {
                result.Message = "الخصم ينفع يتطبق من غير خساره";

                return result;
            }

            // Save each product's own discount the first time only, so
            // changing the brand discount again doesn't lose the original.
            await _context.Products
                .Where(p => p.BrandId == brandId && !p.IsDeleted)
                .ExecuteUpdateAsync(
                    s => s
                        .SetProperty(
                            p => p.DiscountBeforeBrandDiscount,
                            p => p.DiscountBeforeBrandDiscount ?? p.DiscountPercentage)
                        .SetProperty(p => p.DiscountPercentage, percentage),
                    cancellationToken);

            await _context.Brand
                .Where(b => b.Id == brandId)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(b => b.DiscountPercentage, percentage),
                    cancellationToken);

            await transaction.CommitAsync(cancellationToken);

            _cache.Invalidate();

            result.Applied = true;
            result.Message = $"تم تطبيق خصم {percentage}% علي {products.Count} منتج";

            return result;
        }

        public async Task<RemoveBrandDiscountResultDto?> RemoveBrandDiscount(
            int brandId,
            CancellationToken cancellationToken = default)
        {
            await using var transaction =
                await _context.Database.BeginTransactionAsync(cancellationToken);

            var brandUpdated = await _context.Brand
                .Where(b => b.Id == brandId && !b.IsDeleted)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(b => b.DiscountPercentage, 0m),
                    cancellationToken);

            if (brandUpdated == 0)
                return null;

            // Only products still under the brand discount; a product
            // whose discount was edited by hand since then is left alone.
            var restored = await _context.Products
                .Where(p => p.BrandId == brandId && p.DiscountBeforeBrandDiscount != null)
                .ExecuteUpdateAsync(
                    s => s
                        .SetProperty(
                            p => p.DiscountPercentage,
                            p => p.DiscountBeforeBrandDiscount ?? 0m)
                        .SetProperty(p => p.DiscountBeforeBrandDiscount, (decimal?)null),
                    cancellationToken);

            await transaction.CommitAsync(cancellationToken);

            _cache.Invalidate();

            return new RemoveBrandDiscountResultDto
            {
                BrandId = brandId,
                ProductsRestored = restored
            };
        }

        // Same rounding as the order total (OrderService.CalculateUnitPrice).
        private static decimal DiscountedPrice(decimal price, decimal percentage) =>
            Math.Round(
                price - (price * percentage / 100m),
                2,
                MidpointRounding.AwayFromZero);

        // Rounded down to 2 decimals, so the price at this discount
        // is never below the cost.
        private static decimal MaxDiscountWithoutLoss(decimal price, decimal cost)
        {
            if (price <= 0 || cost <= 0)
                return 100;

            if (cost >= price)
                return 0;

            return Math.Floor((price - cost) / price * 100 * 100) / 100;
        }


        // =====================================================
        // DELETE BRAND
        // =====================================================

        public async Task<bool> DeleteBrand(
            int id,
            CancellationToken cancellationToken = default)
        {
            // Set-based UPDATEs instead of loading every product of the
            // brand into memory and rewriting all of their columns.
            // The transaction keeps brand + products all-or-nothing.
            await using var transaction =
                await _context.Database.BeginTransactionAsync(cancellationToken);

            var brandUpdated = await _context.Brand
                .Where(b => b.Id == id && !b.IsDeleted)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(b => b.IsDeleted, true),
                    cancellationToken);

            if (brandUpdated == 0)
                return false;

            // Delete all products belonging to this brand.
            await _context.Products
                .Where(p => p.BrandId == id && !p.IsDeleted)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(p => p.IsDeleted, true),
                    cancellationToken);

            await transaction.CommitAsync(cancellationToken);

            _cache.Invalidate();

            return true;
        }
    }
}
