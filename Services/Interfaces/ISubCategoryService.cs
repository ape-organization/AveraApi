using PharmacyAPI.Models;
using PharmacyAPI.Models.RequestsModels;

namespace PharmacyAPI.Services.Interfaces
{
    public interface ISubCategoryService
    {
        Task<List<SubCategory>> GetAllAsync(
            CancellationToken cancellationToken = default);

        Task<SubCategoryDto?> GetByIdAsync(
            int id,
            CancellationToken cancellationToken = default);

        Task<List<SubCategoryDto>> GetByCategoryIdAsync(
            int categoryId,
            CancellationToken cancellationToken = default);

        Task<SubCategoryDto> CreateAsync(
            CrudSubCategoryDto dto,
            CancellationToken cancellationToken = default);

        Task<bool> UpdateAsync(
            int id,
            CrudSubCategoryDto dto,
            CancellationToken cancellationToken = default);

        Task<bool> DeleteAsync(
            int id,
            CancellationToken cancellationToken = default);

        Task<bool> AddProductAsync(
            int subCategoryId,
            int productId,
            CancellationToken cancellationToken = default);

        Task<bool> RemoveProductAsync(
            int subCategoryId,
            int productId,
            CancellationToken cancellationToken = default);

        Task<bool> SetProductsAsync(
            int subCategoryId,
            List<int> productIds,
            CancellationToken cancellationToken = default);
    }
}
