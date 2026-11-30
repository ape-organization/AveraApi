using Microsoft.EntityFrameworkCore;
using PharmacyAPI.Data;
using PharmacyAPI.Models;
using PharmacyAPI.Models.RequestsModels;
using PharmacyAPI.Services.Interfaces;

namespace PharmacyAPI.Services
{
    public class CategoryService : ICategoryService
    {
        private const string ImageFolder = "categories";

        private readonly PharmacyDbContext _context;
        private readonly IImageService _imageService;
        private readonly ICatalogCache _cache;

        public CategoryService(
            IImageService imageService,
            PharmacyDbContext context,
            ICatalogCache cache)
        {
            _imageService = imageService;
            _context = context;
            _cache = cache;
        }


        // =====================================================
        // GET CATEGORIES FOR MENU
        // =====================================================

        public Task<List<CategoryMenu>> GetCategoriesForMenu(
            CancellationToken cancellationToken = default)
        {
            return _cache.GetOrCreateAsync(
                "categories:menu",
                ct => _context.Categories
                .AsNoTracking()
                .Where(c => !c.IsDeleted)
                .Select(c => new CategoryMenu
                {
                    Id = c.Id,

                    NameEn = c.NameEn,
                    NameAr = c.NameAr,

                    SubCategories = c.SubCategories
                        .Where(sc => !sc.IsDeleted)
                        .OrderBy(sc => sc.NameEn)
                        .Select(sc => new SubCategoryMenuDto
                        {
                            Id = sc.Id,
                            NameEn = sc.NameEn,
                            NameAr = sc.NameAr
                        })
                        .ToList()
                })
                .ToListAsync(ct),
                cancellationToken);
        }


        // =====================================================
        // GET ALL CATEGORIES
        // =====================================================

        public Task<List<Category>> GetCategories(
            CancellationToken cancellationToken = default)
        {
            return _cache.GetOrCreateAsync(
                "categories:all",
                ct => _context.Categories
                    .AsNoTracking()
                    .Where(c => !c.IsDeleted)
                    .ToListAsync(ct),
                cancellationToken);
        }


        // =====================================================
        // GET CATEGORY
        // =====================================================

        public async Task<Category?> GetCategory(
            int id,
            CancellationToken cancellationToken = default)
        {
            return await _context.Categories
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    c => c.Id == id && !c.IsDeleted,
                    cancellationToken);
        }


        // =====================================================
        // CREATE CATEGORY
        // =====================================================

        public async Task<Category> CreateCategory(
            CreateCategoryRequest dto,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(dto);

            var category = new Category
            {
                NameEn = dto.NameEn,
                NameAr = dto.NameAr,
                IsDeleted = false
            };

            if (dto.Image is not null)
            {
                category.ImageUrl = await _imageService.SaveImageAsync(
                    dto.Image,
                    ImageFolder,
                    cancellationToken);
            }

            _context.Categories.Add(category);

            try
            {
                await _context.SaveChangesAsync(cancellationToken);

                _cache.Invalidate();
            }
            catch
            {
                // Don't leave an orphan file behind if the insert failed.
                _imageService.DeleteImage(category.ImageUrl);
                throw;
            }

            return category;
        }


        // =====================================================
        // UPDATE CATEGORY
        // =====================================================

        public async Task UpdateCategory(
            int id,
            CreateCategoryRequest dto,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(dto);

            var category = await _context.Categories
                .FirstOrDefaultAsync(
                    c => c.Id == id && !c.IsDeleted,
                    cancellationToken);

            if (category is null)
                throw new KeyNotFoundException("الفئات غير متوفره");

            category.NameEn = dto.NameEn;
            category.NameAr = dto.NameAr;

            string? oldImageUrl = null;

            if (dto.Image is not null)
            {
                oldImageUrl = category.ImageUrl;

                category.ImageUrl = await _imageService.SaveImageAsync(
                    dto.Image,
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
                if (dto.Image is not null)
                    _imageService.DeleteImage(category.ImageUrl);

                throw;
            }

            // Delete the old image only after the DB update succeeded.
            _imageService.DeleteImage(oldImageUrl);
        }


        // =====================================================
        // DELETE CATEGORY
        // =====================================================

        public async Task DeleteCategory(
            int id,
            CancellationToken cancellationToken = default)
        {
            var category = await _context.Categories
                .Include(c => c.SubCategories)
                .FirstOrDefaultAsync(
                    c => c.Id == id,
                    cancellationToken);

            if (category is null)
                throw new KeyNotFoundException("الفئات غير متوفره");

            var subCategoryIds = category.SubCategories
                .Select(sc => sc.Id)
                .ToList();

            // All products belonging to these subcategories.
            var products = await _context.Products
                .Include(p => p.SubCategories)
                .Where(p =>
                    p.SubCategories.Any(sc =>
                        subCategoryIds.Contains(sc.Id)))
                .ToListAsync(cancellationToken);

            // These entities are already tracked, so EF only writes the
            // changed columns (IsDeleted + the removed links).
            foreach (var product in products)
            {
                product.SubCategories.Clear();
                product.IsDeleted = true;
            }

            foreach (var subCategory in category.SubCategories)
            {
                subCategory.IsDeleted = true;
            }

            category.IsDeleted = true;

            await _context.SaveChangesAsync(cancellationToken);

            _cache.Invalidate();
        }
    }
}
