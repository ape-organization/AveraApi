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
