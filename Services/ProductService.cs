using Microsoft.EntityFrameworkCore;
using PharmacyAPI.Data;
using PharmacyAPI.Models;
using PharmacyAPI.Models.RequestsModels;
using PharmacyAPI.Models.Responses;
using PharmacyAPI.Services.Interfaces;
using System.Linq.Expressions;

namespace PharmacyAPI.Services
{
    public class ProductService : IProductService
    {
        private const string ImageFolder = "products";
        private const int PageSize = 50;

        private readonly PharmacyDbContext _context;
        private readonly IImageService _imageService;
        private readonly ICatalogCache _cache;

        public ProductService(
            IImageService imageService,
            PharmacyDbContext context,
            ICatalogCache cache)
        {
            _imageService = imageService;
            _context = context;
            _cache = cache;
        }

        // Products visible in the store.
        private IQueryable<Product> ActiveProducts =>
            _context.Products
                .AsNoTracking()
                .Where(p => !p.IsDeleted);

        // Can the client order it right now? Calculated in SQL on every
        // read, the same rule the checkout applies in OrderService:
        //   always available || (by stock && received - sold > 0)
        // (sold = every order that isn't cancelled; unavailable = never).
        // The projections below repeat it inline, since EF can't call
        // an expression from inside another one.
        private static readonly Expression<Func<Product, bool>> InStock =
            p => p.Availability == ProductAvailability.AlwaysAvailable ||
                 (p.Availability == ProductAvailability.ByStock &&
                  (p.StockTransactionItems.Sum(i => (int?)i.Quantity) ?? 0) -
                  (p.OrderItems
                      .Where(i => i.Order.Status != OrderStatus.Cancelled)
                      .Sum(i => (int?)i.Quantity) ?? 0) > 0);


        // =====================================================
        // RELATED PRODUCTS (same subcategory)
        // =====================================================

        public Task<List<SubProductResponseDto>> getProductsbySubCategory(
            int subID,
            int productID,
            CancellationToken cancellationToken = default)
        {
            return _cache.GetOrCreateAsync(
                $"products:related:{subID}:{productID}",
                ct => ActiveProducts
                    .Where(p =>
                        p.Id != productID &&
                        p.SubCategories.Any(sc => sc.Id == subID))
                    .OrderByDescending(p => p.CreatedAt)
                    .Take(30)
                    .Select(MapProduct)
                    .ToListAsync(ct),
                cancellationToken);
        }


        // =====================================================
        // NEW ARRIVALS
        // =====================================================

        public Task<List<SubProductResponseDto>> GetNewArrivalProducts(
            CancellationToken cancellationToken = default)
        {
            return _cache.GetOrCreateAsync(
                "products:new",
                ct =>
                {
                    var fromDate = DateTime.UtcNow.AddMonths(-1);

                    return ActiveProducts
                        .Where(p => p.CreatedAt >= fromDate)
                        .OrderByDescending(p => p.CreatedAt)
                        .Take(50)
                        .Select(MapProduct)
                        .ToListAsync(ct);
                },
                cancellationToken);
        }


        // =====================================================
        // GET PRODUCTS (paged, filtered)
        // =====================================================

        public Task<PagedResponse<ProductResponseDto>> GetProducts(
            int page = 1,
            int? categoryId = null,
            int? subCategoryId = null,
            int? brandId = null,
            bool? offers = null,
            CancellationToken cancellationToken = default)
        {
            page = Math.Max(page, 1);

            return _cache.GetOrCreateAsync(
                $"products:list:{page}:{categoryId}:{subCategoryId}:{brandId}:{offers == true}",
                ct => QueryProducts(page, categoryId, subCategoryId, brandId, offers, ct),
                cancellationToken);
        }

        private async Task<PagedResponse<ProductResponseDto>> QueryProducts(
            int page,
            int? categoryId,
            int? subCategoryId,
            int? brandId,
            bool? offers,
            CancellationToken cancellationToken)
        {
            var query = ActiveProducts;

            // SubCategory has a global !IsDeleted query filter, so the
            // navigation below already skips deleted subcategories.
            if (categoryId.HasValue)
            {
                query = query.Where(p =>
                    p.SubCategories.Any(sc => sc.CategoryId == categoryId.Value));
            }

            if (subCategoryId.HasValue)
            {
                query = query.Where(p =>
                    p.SubCategories.Any(sc => sc.Id == subCategoryId.Value));
            }

            if (brandId.HasValue)
                query = query.Where(p => p.BrandId == brandId.Value);

            if (offers == true)
                query = query.Where(p => p.DiscountPercentage > 0);

            var totalCount = await query.CountAsync(cancellationToken);

            var totalPages = (int)Math.Ceiling(totalCount / (double)PageSize);

            // Skip the second query when the page is empty anyway.
            var products = page > totalPages
                ? []
                : await query
                    .OrderByDescending(p => p.CreatedAt)
                    .Skip((page - 1) * PageSize)
                    .Take(PageSize)
                    .Select(MapAllProduct)
                    .ToListAsync(cancellationToken);

            return new PagedResponse<ProductResponseDto>
            {
                Items = products,
                TotalCount = totalCount,
                Page = page,
                PageSize = PageSize,
                TotalPages = totalPages,
                HasMore = page < totalPages
            };
        }


        // =====================================================
        // ADMIN PRODUCTS (always fresh, not cached)
        // =====================================================

        public Task<List<ProductResponseDto>> GetAdminProducts(
            CancellationToken cancellationToken = default)
        {
            return ActiveProducts
                .OrderByDescending(p => p.CreatedAt)
                .Select(MapAllProduct)
                .ToListAsync(cancellationToken);
        }


        // =====================================================
        // GET PRODUCT BY ID
        // =====================================================

        public Task<ProductResponseDto?> GetProduct(
            int id,
            CancellationToken cancellationToken = default)
        {
            return _cache.GetOrCreateAsync(
                $"products:one:{id}",
                ct => ActiveProducts
                    .Where(p => p.Id == id)
                    .Select(MapAllProduct)
                    .FirstOrDefaultAsync(ct),
                cancellationToken);
        }


        // =====================================================
        // SEARCH BY NAME
        // =====================================================

        public async Task<List<ProductResponseDto>> GetProductsByName(
            string name,
            CancellationToken cancellationToken = default)
        {
            name = name?.Trim() ?? string.Empty;

            if (name.Length == 0)
                return [];

            // Escape LIKE wildcards so "%" or "_" typed by the user
            // are matched literally instead of matching everything.
            var pattern = "%" + EscapeLike(name) + "%";

            return await ActiveProducts
                .Where(p =>
                    EF.Functions.Like(p.NameEn, pattern, LikeEscape) ||
                    EF.Functions.Like(p.NameAr, pattern, LikeEscape))
                .OrderByDescending(p => p.CreatedAt)
                .Take(20)
                .Select(MapAllProduct)
                .ToListAsync(cancellationToken);
        }

        private const string LikeEscape = "\\";

        private static string EscapeLike(string value) =>
            value
                .Replace(LikeEscape, LikeEscape + LikeEscape)
                .Replace("%", LikeEscape + "%")
                .Replace("_", LikeEscape + "_")
                .Replace("[", LikeEscape + "[");


        // =====================================================
        // GET PRODUCTS BY IDS (cart)
        // =====================================================

        public async Task<List<ProductResponseDto>> GetProductsByIds(
            List<int> productIds,
            CancellationToken cancellationToken = default)
        {
            if (productIds == null || productIds.Count == 0)
                return [];

            // Capped so a huge payload can't produce a huge IN (...) query.
            var ids = productIds
                .Where(id => id > 0)
                .Distinct()
                .Take(200)
                .ToList();

            if (ids.Count == 0)
                return [];

            return await ActiveProducts
                .Where(p => ids.Contains(p.Id))
                .OrderByDescending(p => p.CreatedAt)
                .Select(MapAllProduct)
                .ToListAsync(cancellationToken);
        }


        // =====================================================
        // DISCOUNTED PRODUCTS
        // =====================================================

        public Task<List<SubProductResponseDto>> GetDiscountedProducts(
            CancellationToken cancellationToken = default)
        {
            return _cache.GetOrCreateAsync(
                "products:discounted",
                ct => ActiveProducts
                    .Where(p => p.DiscountPercentage > 0)
                    .OrderByDescending(p => p.CreatedAt)
                    .Select(MapProduct)
                    .ToListAsync(ct),
                cancellationToken);
        }


        // =====================================================
        // BEST SELLERS
        // =====================================================

        public Task<List<SubProductResponseDto>> GetBestSellerProducts(
            int count = 10,
            CancellationToken cancellationToken = default)
        {
            count = Math.Clamp(count, 1, 100);

            return _cache.GetOrCreateAsync(
                $"products:best:{count}",
                ct => QueryBestSellers(count, ct),
                cancellationToken);
        }

        private async Task<List<SubProductResponseDto>> QueryBestSellers(
            int count,
            CancellationToken cancellationToken)
        {
            var fromDate = DateTime.UtcNow.AddMonths(-2);

            // Rank in-stock products by number of distinct confirmed orders.
            var bestSellerIds = await ActiveProducts
                .Where(InStock)
                .Select(p => new
                {
                    p.Id,
                    OrderCount = p.OrderItems
                        .Where(oi =>
                            oi.Order.Status == OrderStatus.Confirmed &&
                            oi.Order.OrderDate >= fromDate)
                        .Select(oi => oi.OrderId)
                        .Distinct()
                        .Count()
                })
                .Where(x => x.OrderCount > 0)
                .OrderByDescending(x => x.OrderCount)
                .ThenBy(x => x.Id)
                .Take(count)
                .Select(x => x.Id)
                .ToListAsync(cancellationToken);

            if (bestSellerIds.Count == 0)
                return [];

            var products = await ActiveProducts
                .Where(p => bestSellerIds.Contains(p.Id))
                .Select(MapProduct)
                .ToListAsync(cancellationToken);

            // Keep the sales ranking order.
            var rank = bestSellerIds
                .Select((id, index) => (id, index))
                .ToDictionary(x => x.id, x => x.index);

            return products
                .OrderBy(p => rank[p.Id])
                .ToList();
        }


        // =====================================================
        // CHECK PRODUCT EXISTS
        // =====================================================
        public async Task<bool> CheckProductExists(
            string name,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(name))
                return false;

            name = name.Trim();

            return await _context.Products
                .AsNoTracking()
                .AnyAsync(
                    p =>
                        !p.IsDeleted &&
                        p.NameEn == name,
                    cancellationToken);
        }

        // =====================================================
        // CREATE PRODUCT
        // =====================================================

        public async Task<ProductDto> CreateProduct(
            ProductDto dto,
            CancellationToken cancellationToken = default)
        {
            if (dto == null)
                throw new ArgumentNullException(nameof(dto));

            ValidateProduct(
                dto.NameEn,
                dto.NameAr,
                dto.Price,
                dto.ActualPrice,
                dto.StockQuantity,
                dto.DiscountPercentage);

            var nameEn = dto.NameEn.Trim();

            // =================================================
            // DUPLICATE NAME
            // =================================================

            var duplicateName = await _context.Products
                .AsNoTracking()
                .AnyAsync(
                    p =>
                        !p.IsDeleted &&
                        p.NameEn == nameEn,
                    cancellationToken);

            if (duplicateName)
            {
                throw new InvalidOperationException(
                    "منتج بنفس الاسم بالانجليزيه موجود من قبل ");
            }

            await EnsureBrandExistsAsync(dto.BrandId, cancellationToken);

            var subCategories = await LoadSubCategoriesAsync(
                dto.SubCategoryIds,
                cancellationToken);

            // =================================================
            // IMAGE
            // =================================================

            string? imageUrl = null;

            try
            {
                if (dto.Image != null)
                {
                    imageUrl = await _imageService.SaveImageAsync(
                        dto.Image,
                        ImageFolder,
                        cancellationToken);
                }

                // =================================================
                // CREATE PRODUCT
                // =================================================

                var product = new Product
                {
                    NameEn = nameEn,
                    NameAr = dto.NameAr.Trim(),

                    DescriptionEn = NormalizeOptional(dto.DescriptionEn),
                    DescriptionAr = NormalizeOptional(dto.DescriptionAr),

                    Price = dto.Price,
                    ActualPrice = dto.ActualPrice,
                    StockQuantity = dto.StockQuantity,
                    Availability = dto.Availability,
                    DiscountPercentage = dto.DiscountPercentage,
                    BrandId = dto.BrandId,
                    ImageUrl = imageUrl,
                    IsDeleted = false
                };

                foreach (var subCategory in subCategories)
                {
                    product.SubCategories.Add(subCategory);
                }

                _context.Products.Add(product);

                await _context.SaveChangesAsync(cancellationToken);

                _cache.Invalidate();

                // =================================================
                // RETURN DTO
                // =================================================

                dto.Id = product.Id;
                dto.ImageUrl = product.ImageUrl;
                // No stock received yet: only orderable if always available.
                dto.IsInStock =
                    product.Availability == ProductAvailability.AlwaysAvailable;

                return dto;
            }
            catch
            {
                // Delete uploaded image if DB operation fails
                if (!string.IsNullOrWhiteSpace(imageUrl))
                {
                    _imageService.DeleteImage(imageUrl);
                }

                throw;
            }
        }

        // =====================================================
        // UPDATE PRODUCT
        // =====================================================

        public async Task<bool> UpdateProduct(
            int id,
            UpdateProductDto dto,
            CancellationToken cancellationToken = default)
        {
            if (dto == null)
                throw new ArgumentNullException(nameof(dto));

            ValidateProduct(
                dto.NameEn,
                dto.NameAr,
                dto.Price,
                dto.ActualPrice,
                dto.StockQuantity,
                dto.DiscountPercentage);

            var nameEn = dto.NameEn.Trim();

            // =================================================
            // GET PRODUCT
            // =================================================

            var product = await _context.Products
                .Include(p => p.SubCategories)
                .FirstOrDefaultAsync(
                    p =>
                        p.Id == id &&
                        !p.IsDeleted,
                    cancellationToken);

            if (product is null)
                return false;

            // =================================================
            // DUPLICATE NAME
            // =================================================

            var duplicateName = await _context.Products
                .AsNoTracking()
                .AnyAsync(
                    p =>
                        p.Id != id &&
                        !p.IsDeleted &&
                        p.NameEn == nameEn,
                    cancellationToken);

            if (duplicateName)
            {
                throw new InvalidOperationException(
                    "منتج اخر بنفس الاسم الانجليزي موجود بالفعل ");
            }

            await EnsureBrandExistsAsync(dto.BrandId, cancellationToken);

            var subCategories = await LoadSubCategoriesAsync(
                dto.SubCategoryIds,
                cancellationToken);

            // =================================================
            // IMAGE
            // =================================================

            var oldImageUrl = product.ImageUrl;
            string? newImageUrl = null;

            try
            {
                if (dto.Image != null)
                {
                    newImageUrl = await _imageService.SaveImageAsync(
                        dto.Image,
                        ImageFolder,
                        cancellationToken);

                    product.ImageUrl = newImageUrl;
                }

                // =================================================
                // UPDATE BASIC DATA
                // =================================================

                product.NameEn = nameEn;
                product.NameAr = dto.NameAr.Trim();
                
                product.DescriptionEn = NormalizeOptional(dto.DescriptionEn);
                product.DescriptionAr = NormalizeOptional(dto.DescriptionAr);

                product.Price = dto.Price;
                product.ActualPrice = dto.ActualPrice;
                product.StockQuantity = dto.StockQuantity;
                product.Availability = dto.Availability ?? product.Availability;

                // A discount edited by hand is no longer the brand discount,
                // so removing the brand discount must not overwrite it.
                if (product.DiscountPercentage != dto.DiscountPercentage)
                    product.DiscountBeforeBrandDiscount = null;

                product.DiscountPercentage = dto.DiscountPercentage;
                product.BrandId = dto.BrandId;

                // =================================================
                // UPDATE SUBCATEGORIES
                // =================================================

                // Only remove/add the links that actually changed,
                // instead of clearing and re-inserting all of them.
                var newSubCategoryIds = subCategories
                    .Select(sc => sc.Id)
                    .ToHashSet();

                foreach (var existing in product.SubCategories
                    .Where(sc => !newSubCategoryIds.Contains(sc.Id))
                    .ToList())
                {
                    product.SubCategories.Remove(existing);
                }

                var currentSubCategoryIds = product.SubCategories
                    .Select(sc => sc.Id)
                    .ToHashSet();

                foreach (var subCategory in subCategories
                    .Where(sc => !currentSubCategoryIds.Contains(sc.Id)))
                {
                    product.SubCategories.Add(subCategory);
                }

                // =================================================
                // SAVE
                // =================================================

                await _context.SaveChangesAsync(cancellationToken);

                _cache.Invalidate();

                // Delete old image only after successful DB update
                if (dto.Image != null)
                {
                    if (!string.IsNullOrWhiteSpace(oldImageUrl) &&
                    !string.Equals(
                        oldImageUrl,
                        newImageUrl,
                        StringComparison.OrdinalIgnoreCase))
                    {
                        _imageService.DeleteImage(oldImageUrl);
                    }
                }
            }
            catch
            {
                // Remove newly uploaded image if DB update failed
                if (!string.IsNullOrWhiteSpace(newImageUrl))
                {
                    _imageService.DeleteImage(newImageUrl);
                }

                throw;
            }

            return true;
        }

        // =====================================================
        // REMOVE DISCOUNT
        // =====================================================

        public async Task<ProductResponseDto?> RemoveDiscount(
            int id,
            CancellationToken cancellationToken = default)
        {
            // Single UPDATE statement; no need to load the entity first.
            var updated = await _context.Products
                .Where(p => p.Id == id && !p.IsDeleted)
                .ExecuteUpdateAsync(
                    s => s
                        .SetProperty(p => p.DiscountPercentage, 0m)
                        .SetProperty(p => p.DiscountBeforeBrandDiscount, (decimal?)null),
                    cancellationToken);

            if (updated == 0)
                return null;

            _cache.Invalidate();

            return await GetProduct(id, cancellationToken);
        }

        // =====================================================
        // DELETE PRODUCT
        // =====================================================

        public async Task<bool> DeleteProduct(
            int id,
            CancellationToken cancellationToken = default)
        {
            // Soft delete in a single UPDATE statement that only touches IsDeleted
            // (previously Update() rewrote every column after a separate SELECT).
            var deleted = await _context.Products
                .Where(p => p.Id == id && !p.IsDeleted)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(p => p.IsDeleted, true),
                    cancellationToken);

            if (deleted == 0)
                return false;

            _cache.Invalidate();

            return true;
        }

        // =====================================================
        // SHARED CREATE / UPDATE HELPERS
        // =====================================================

        private static void ValidateProduct(
            string? nameEn,
            string? nameAr,
            decimal price,
            decimal actualPrice,
            int stockQuantity,
            decimal discountPercentage)
        {
            if (string.IsNullOrWhiteSpace(nameEn))
                throw new InvalidOperationException(
                    "الاسم بالانجليزيه مطلوب");

            if (string.IsNullOrWhiteSpace(nameAr))
                throw new InvalidOperationException(
                    "الاسم بالعربيه مطلوب");

            if (price < 0)
                throw new InvalidOperationException(
                    "السعر لا يمكن ان يكون بالسالب");

            if (actualPrice < 0)
                throw new InvalidOperationException(
                    "سعر الشراء لا يمكن ان يكون بالسالب");

            if (stockQuantity < 0)
                throw new InvalidOperationException(
                    "الكميه لا يمكن ان تكون اقل من الصفر");

            if (discountPercentage < 0 || discountPercentage > 100)
                throw new InvalidOperationException(
                    "النسبه يجب ان تكون من 0 الي 100");

            // The cost price can't be higher than the selling price after discount.
            var discountedPrice = price - (price * discountPercentage / 100);

            if (actualPrice > discountedPrice)
                throw new InvalidOperationException(
                    "السعر الفعلي يجب ان يكون اقل من السعر بعد الخصم");
        }

        private async Task EnsureBrandExistsAsync(
            int brandId,
            CancellationToken cancellationToken)
        {
            var brandExists = await _context.Brand
                .AsNoTracking()
                .AnyAsync(
                    b => b.Id == brandId && !b.IsDeleted,
                    cancellationToken);

            if (!brandExists)
                throw new KeyNotFoundException("العلامه التجارية غير متوفره");
        }

        // Returns tracked subcategories so they can be linked to the product.
        private async Task<List<SubCategory>> LoadSubCategoriesAsync(
            List<int>? requestedIds,
            CancellationToken cancellationToken)
        {
            var subCategoryIds = (requestedIds ?? [])
                .Where(id => id > 0)
                .Distinct()
                .ToList();

            if (subCategoryIds.Count == 0)
                return [];

            var subCategories = await _context.SubCategories
                .Where(sc =>
                    subCategoryIds.Contains(sc.Id) &&
                    !sc.IsDeleted)
                .ToListAsync(cancellationToken);

            if (subCategories.Count != subCategoryIds.Count)
                throw new KeyNotFoundException(
                    "واحده او اكتر من الفئات الفرعيه غير متوفره");

            return subCategories;
        }

        private static string? NormalizeOptional(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        // =====================================================
        // PRODUCT DTO PROJECTION
        // =====================================================
        // Built once and reused instead of rebuilding the expression tree per call.
        private static readonly Expression<Func<Product, SubProductResponseDto>> MapProduct =
            p => new SubProductResponseDto
            {
                Id = p.Id,

                NameEn = p.NameEn,
                NameAr = p.NameAr,
                ActualPrice = p.ActualPrice,
                Price = p.Price,
                // Same rule as InStock.
                IsInStock = p.Availability == ProductAvailability.AlwaysAvailable ||
                    (p.Availability == ProductAvailability.ByStock &&
                     (p.StockTransactionItems.Sum(i => (int?)i.Quantity) ?? 0) -
                     (p.OrderItems
                         .Where(i => i.Order.Status != OrderStatus.Cancelled)
                         .Sum(i => (int?)i.Quantity) ?? 0) > 0),

                ImageUrl = p.ImageUrl,

                DiscountPercentage = p.DiscountPercentage,
                Brand = p.Brand == null
                    ? null
                    : new BrandResponseDto
                    {
                        Id = p.Brand.Id,
                        NameEn = p.Brand.NameEn,
                        NameAr = p.Brand.NameAr
                    },

                BrandId = p.BrandId
            };

        private static readonly Expression<Func<Product, ProductResponseDto>> MapAllProduct =
            p => new ProductResponseDto
            {
                Id = p.Id,

                NameEn = p.NameEn,
                NameAr = p.NameAr,

                DescriptionEn = p.DescriptionEn,
                DescriptionAr = p.DescriptionAr,
                ActualPrice = p.ActualPrice,
                Price = p.Price,
                StockQuantity = p.StockQuantity,
                // Same rule as InStock.
                IsInStock = p.Availability == ProductAvailability.AlwaysAvailable ||
                    (p.Availability == ProductAvailability.ByStock &&
                     (p.StockTransactionItems.Sum(i => (int?)i.Quantity) ?? 0) -
                     (p.OrderItems
                         .Where(i => i.Order.Status != OrderStatus.Cancelled)
                         .Sum(i => (int?)i.Quantity) ?? 0) > 0),
                Availability = p.Availability,

                ImageUrl = p.ImageUrl,

                DiscountPercentage = p.DiscountPercentage,
              

                BrandId = p.BrandId,

                Brand = p.Brand == null
                    ? null
                    : new BrandResponseDto
                    {
                        Id = p.Brand.Id,
                        NameEn = p.Brand.NameEn,
                        NameAr = p.Brand.NameAr,
                        ImageUrl = p.Brand.ImageUrl
                    },

                SubCategories = p.SubCategories
                    .Where(sc => !sc.IsDeleted)
                    .Select(sc => new SubCategoryResponseDto
                    {
                        Id = sc.Id,
                        NameEn = sc.NameEn,
                        NameAr = sc.NameAr,
                        CategoryId = sc.CategoryId,
                        CategoryNameAr = sc.Category.NameAr,
                        CategoryNameEn = sc.Category.NameEn
                    })
                    .ToList()
            };
    }
}
