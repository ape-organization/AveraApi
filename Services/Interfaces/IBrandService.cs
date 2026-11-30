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

        Task<bool> DeleteBrand(
            int id,
            CancellationToken cancellationToken = default);
    }
}
