using PharmacyAPI.Models.RequestsModels;
using PharmacyAPI.Models.Responses;

namespace PharmacyAPI.Services.Interfaces
{
    public interface IProductService
    {
        Task<PagedResponse<ProductResponseDto>> GetProducts(
            int page = 1,
            int? categoryId = null,
            int? subCategoryId = null,
            int? brandId = null,
            bool? offers = null,
            CancellationToken cancellationToken = default);

        Task<List<ProductResponseDto>> GetAdminProducts(
            CancellationToken cancellationToken = default);

        Task<ProductResponseDto?> GetProduct(
            int id,
            CancellationToken cancellationToken = default);

        Task<List<ProductResponseDto>> GetProductsByName(
            string name,
            CancellationToken cancellationToken = default);

        Task<List<ProductResponseDto>> GetProductsByIds(
            List<int> productIds,
            CancellationToken cancellationToken = default);

        Task<List<SubProductResponseDto>> GetDiscountedProducts(
            CancellationToken cancellationToken = default);

        Task<List<SubProductResponseDto>> GetBestSellerProducts(
            int count = 10,
            CancellationToken cancellationToken = default);

        Task<List<SubProductResponseDto>> GetNewArrivalProducts(
            CancellationToken cancellationToken = default);

        Task<List<SubProductResponseDto>> getProductsbySubCategory(
            int subID,
            int productID,
            CancellationToken cancellationToken = default);

        Task<bool> CheckProductExists(
            string name,
            CancellationToken cancellationToken = default);

        Task<ProductDto> CreateProduct(
            ProductDto dto,
            CancellationToken cancellationToken = default);

        Task<bool> UpdateProduct(
            int id,
            UpdateProductDto dto,
            CancellationToken cancellationToken = default);

        Task<ProductResponseDto?> RemoveDiscount(
            int id,
            CancellationToken cancellationToken = default);

        Task<bool> DeleteProduct(
            int id,
            CancellationToken cancellationToken = default);
    }
}
