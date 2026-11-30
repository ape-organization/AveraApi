using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using PharmacyAPI.Data;
using PharmacyAPI.Models;
using PharmacyAPI.Models.RequestsModels;
using PharmacyAPI.Services.Interfaces;

namespace PharmacyAPI.Services
{
    public class WebsiteVisitService : IWebsiteVisitService
    {
        // Matches the column's HasMaxLength(100).
        private const int MaxVisitorIdLength = 100;

        private readonly PharmacyDbContext _context;
        private readonly IMemoryCache _cache;

        public WebsiteVisitService(
            PharmacyDbContext context,
            IMemoryCache cache)
        {
            _context = context;
            _cache = cache;
        }

        public async Task RecordVisit(
            string visitorId,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(visitorId))
                return;

            visitorId = visitorId.Trim();

            // Longer values would fail the insert anyway.
            if (visitorId.Length > MaxVisitorIdLength)
                return;

            // Don't record the same visitor more than once per day.
            var now = DateTime.UtcNow;
            var today = now.Date;
            var tomorrow = today.AddDays(1);

            // This endpoint runs on every page load: visitors already seen
            // today are answered from memory without touching the database.
            var cacheKey = $"visit:{today:yyyyMMdd}:{visitorId}";

            if (_cache.TryGetValue(cacheKey, out _))
                return;

            var alreadyVisited = await _context.websiteVisits
                .AsNoTracking()
                .AnyAsync(
                    x =>
                        x.VisitorId == visitorId &&
                        x.VisitedAt >= today &&
                        x.VisitedAt < tomorrow,
                    cancellationToken);

            if (!alreadyVisited)
            {
                _context.websiteVisits.Add(new WebsiteVisit
                {
                    VisitorId = visitorId,
                    VisitedAt = now
                });

                await _context.SaveChangesAsync(cancellationToken);
            }

            _cache.Set(cacheKey, true, new DateTimeOffset(tomorrow, TimeSpan.Zero));
        }

        public async Task<MonthlyVisitorsDto> GetCurrentMonthVisitors(
            CancellationToken cancellationToken = default)
        {
            var now = DateTime.UtcNow;

            var startOfMonth = new DateTime(
                now.Year,
                now.Month,
                1,
                0,
                0,
                0,
                DateTimeKind.Utc);

            var startOfNextMonth = startOfMonth.AddMonths(1);

            var visitors = await _context.websiteVisits
                .AsNoTracking()
                .Where(x =>
                    x.VisitedAt >= startOfMonth &&
                    x.VisitedAt < startOfNextMonth)
                .Select(x => x.VisitorId)
                .Distinct()
                .CountAsync(cancellationToken);

            return new MonthlyVisitorsDto
            {
                Year = startOfMonth.Year,
                Month = startOfMonth.Month,
                Visitors = visitors
            };
        }
    }
}
