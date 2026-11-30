using PharmacyAPI.Models.RequestsModels;

namespace PharmacyAPI.Services.Interfaces
{
    public interface IWebsiteVisitService
    {
        Task RecordVisit(
            string visitorId,
            CancellationToken cancellationToken = default);

        Task<MonthlyVisitorsDto> GetCurrentMonthVisitors(
            CancellationToken cancellationToken = default);
    }
}
