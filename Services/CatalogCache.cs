using Microsoft.Extensions.Caching.Memory;
using PharmacyAPI.Services.Interfaces;

namespace PharmacyAPI.Services
{
    public sealed class CatalogCache : ICatalogCache, IDisposable
    {
        private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

        // Own cache instance with a size limit, so random query values
        // (page=99999, unknown ids, ...) can't grow memory without bound.
        // It is separate from the shared IMemoryCache used for OTPs.
        private readonly MemoryCache _cache = new(new MemoryCacheOptions
        {
            SizeLimit = 2000
        });

        // Part of every key: bumping it makes all existing entries unreachable
        // at once (they then expire or get evicted on their own).
        private long _version;

        public async Task<T> GetOrCreateAsync<T>(
            string key,
            Func<CancellationToken, Task<T>> factory,
            CancellationToken cancellationToken = default)
        {
            var versionedKey = $"{Interlocked.Read(ref _version)}:{key}";

            if (_cache.TryGetValue(versionedKey, out T? cached) && cached is not null)
                return cached;

            var value = await factory(cancellationToken);

            // "Not found" results aren't cached.
            if (value is null)
                return value;

            _cache.Set(versionedKey, value, new MemoryCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = Lifetime,
                Size = 1
            });

            return value;
        }

        public void Invalidate()
        {
            Interlocked.Increment(ref _version);
            _cache.Compact(1.0);
        }

        public void Dispose() => _cache.Dispose();
    }
}
