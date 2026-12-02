using PharmacyAPI.Models.RequestsModels;

namespace PharmacyAPI.Services.Interfaces
{
    public interface IInventoryAnalyticsService
    {
        /// <summary>
        /// ABC/XYZ class of every product. <paramref name="classFilter"/>
        /// accepts "A", "X" or a full class such as "AX".
        /// </summary>
        Task<ClassificationResultDto> GetClassification(
            AbcBasis basis = AbcBasis.Revenue,
            string? classFilter = null,
            CancellationToken cancellationToken = default);

        Task<ClassificationMatrixDto> GetMatrix(
            AbcBasis basis = AbcBasis.Revenue,
            CancellationToken cancellationToken = default);

        Task<ProductForecastDto?> GetForecast(
            int productId,
            int horizon = 4,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Products at or below their reorder point, most important first.
        /// </summary>
        Task<List<ProductForecastDto>> GetReorderSuggestions(
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Stock that is not moving (promotion candidates),
        /// largest tied-up value first.
        /// </summary>
        Task<List<SlowMovingProductDto>> GetSlowMoving(
            int? idleDays = null,
            CancellationToken cancellationToken = default);
    }
}
