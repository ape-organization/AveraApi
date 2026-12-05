namespace PharmacyAPI.Services
{
    /// <summary>
    /// Converts between UTC (how dates are stored) and the business
    /// time zone (how months and days are counted).
    /// </summary>
    public class BusinessClock
    {
        private const string DefaultTimeZone = "Africa/Cairo";

        public TimeZoneInfo TimeZone { get; }

        public BusinessClock(IConfiguration configuration)
        {
            // IANA ids (e.g. "Africa/Cairo") work on both Linux and Windows.
            TimeZone = TimeZoneInfo.FindSystemTimeZoneById(
                configuration["Orders:TimeZone"] ?? DefaultTimeZone);
        }

        public DateTime LocalNow =>
            TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZone);

        /// <summary>
        /// UTC start (inclusive) and end (exclusive) of a local month.
        /// </summary>
        public (DateTime Start, DateTime End) MonthRange(int year, int month)
        {
            var localStart = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Unspecified);

            return (ToUtc(localStart), ToUtc(localStart.AddMonths(1)));
        }

        /// <summary>
        /// The month <paramref name="offset"/> months away from the
        /// current one (0 = this month, -1 = last month).
        /// </summary>
        public (int Year, int Month) RelativeMonth(int offset)
        {
            var date = new DateTime(LocalNow.Year, LocalNow.Month, 1).AddMonths(offset);

            return (date.Year, date.Month);
        }

        /// <summary>
        /// Dates without a kind (e.g. "2026-12-05" from a form) are
        /// local business time; UTC and local-kind dates are kept as is.
        /// </summary>
        public DateTime ToUtc(DateTime value)
        {
            if (value.Kind == DateTimeKind.Utc)
                return value;

            if (value.Kind == DateTimeKind.Local)
                return value.ToUniversalTime();

            // A time skipped by the summer-time change (e.g. midnight on
            // the last Friday of April in Egypt) doesn't exist and would
            // throw; move it past the gap.
            while (TimeZone.IsInvalidTime(value))
                value = value.AddMinutes(30);

            return TimeZoneInfo.ConvertTimeToUtc(value, TimeZone);
        }
    }
}
