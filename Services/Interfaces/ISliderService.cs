using PharmacyAPI.Models;
using PharmacyAPI.Models.RequestsModels;

namespace PharmacyAPI.Services.Interfaces
{
    public interface ISliderService
    {
        Task<List<Slider>> GetSliders(
            CancellationToken cancellationToken = default);

        Task<Slider> CreateSlider(
            sliderDto dto,
            CancellationToken cancellationToken = default);

        Task UpdateSlider(
            int id,
            sliderDto dto,
            CancellationToken cancellationToken = default);
    }
}
