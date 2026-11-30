using PharmacyAPI.Models;
using PharmacyAPI.Models.RequestsModels;

namespace PharmacyAPI.Services.Interfaces
{
    public interface ICategoryService
    {
        Task<List<Category>> GetCategories(
            CancellationToken cancellationToken = default);

        Task<Category?> GetCategory(
            int id,
            CancellationToken cancellationToken = default);

        Task<List<CategoryMenu>> GetCategoriesForMenu(
            CancellationToken cancellationToken = default);

        Task<Category> CreateCategory(
            CreateCategoryRequest dto,
            CancellationToken cancellationToken = default);

        Task UpdateCategory(
            int id,
            CreateCategoryRequest dto,
            CancellationToken cancellationToken = default);

        Task DeleteCategory(
            int id,
            CancellationToken cancellationToken = default);
    }
}
