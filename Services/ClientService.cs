using Microsoft.EntityFrameworkCore;
using PharmacyAPI.Data;
using PharmacyAPI.Models;
using PharmacyAPI.Services.Interfaces;

namespace PharmacyAPI.Services
{
    public class ClientService : IClientService
    {
        private readonly PharmacyDbContext _context;

        public ClientService(PharmacyDbContext context)
        {
            _context = context;
        }

        // =====================================================
        // GET CLIENT BY PHONE
        // =====================================================

        public async Task<Client?> GetByPhone(
            string phone,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(phone))
                return null;

            phone = phone.Trim();

            return await _context.Clients
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    x => x.PhoneNumber == phone,
                    cancellationToken);
        }
    }
}
