using PharmacyAPI.Models;

namespace PharmacyAPI.Services.Interfaces
{
    public interface IClientService
    {
        Task<Client?> GetByPhone(
            string phone,
            CancellationToken cancellationToken = default);
    }
}
