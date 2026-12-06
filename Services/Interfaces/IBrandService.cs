using PharmacyAPI.Models;
using PharmacyAPI.Models.RequestsModels;

namespace PharmacyAPI.Services.Interfaces
{
    public interface IBrandService
    {
        Task<List<Brand>> GetBrands(
            CancellationToken cancellationToken = default);

        Task<Brand?> GetBrand(
            int id,
            CancellationToken cancellationToken = default);

        Task<Brand> CreateBrand(
            BrandRequest request,
            CancellationToken cancellationToken = default);

        Task<bool> UpdateBrand(
            int id,
            BrandRequest request,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Dry run: would this discount sell any product below cost?
        /// Null if the brand doesn't exist.
        /// </summary>
        Task<BrandDiscountResultDto?> CheckBrandDiscount(
            int brandId,
            decimal percentage,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Applies the discount to every product of the brand, or nothing
        /// if any product would be sold below cost (Applied = false).
        /// Null if the brand doesn't exist.
        /// </summary>
        Task<BrandDiscountResultDto?> ApplyBrandDiscount(
            int brandId,
            decimal percentage,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Restores each product's own discount from before the brand discount.
        /// Null if the brand doesn't exist.
        /// </summary>
        Task<RemoveBrandDiscountResultDto?> RemoveBrandDiscount(
            int brandId,
            CancellationToken cancellationToken = default);

        Task<bool> DeleteBrand(
            int id,
            CancellationToken cancellationToken = default);
    }
}
