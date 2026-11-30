namespace PharmacyAPI.Services.Interfaces
{
    /// <summary>
    /// Short-lived cache for public catalog reads (products, brands,
    /// categories, sliders). Any catalog write calls <see cref="Invalidate"/>,
    /// so admins see their changes immediately.
    /// </summary>
    public interface ICatalogCache
    {
        Task<T> GetOrCreateAsync<T>(
            string key,
            Func<CancellationToken, Task<T>> factory,
            CancellationToken cancellationToken = default);

        void Invalidate();
    }
}
