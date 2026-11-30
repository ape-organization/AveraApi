using Microsoft.EntityFrameworkCore;
using PharmacyAPI.Data;
using PharmacyAPI.Models;
using PharmacyAPI.Models.RequestsModels;
using PharmacyAPI.Services.Interfaces;

namespace PharmacyAPI.Services
{
    public class SliderService : ISliderService
    {
        private const string ImageFolder = "sliders";

        private readonly PharmacyDbContext _context;
        private readonly IImageService _imageService;
        private readonly ICatalogCache _cache;

        public SliderService(
            PharmacyDbContext context,
            IImageService imageService,
            ICatalogCache cache)
        {
            _context = context;
            _imageService = imageService;
            _cache = cache;
        }

        // =====================================================
        // GET ALL SLIDERS
        // =====================================================

        public Task<List<Slider>> GetSliders(
            CancellationToken cancellationToken = default)
        {
            return _cache.GetOrCreateAsync(
                "sliders:all",
                ct => _context.Sliders
                    .AsNoTracking()
                    .ToListAsync(ct),
                cancellationToken);
        }


        // =====================================================
        // CREATE SLIDER
        // =====================================================

        public async Task<Slider> CreateSlider(
            sliderDto dto,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(dto);

            var slider = new Slider();

            if (dto.Image is not null)
            {
                slider.ImageUrl = await _imageService.SaveImageAsync(
                    dto.Image,
                    ImageFolder,
                    cancellationToken);
            }

            _context.Sliders.Add(slider);

            try
            {
                await _context.SaveChangesAsync(cancellationToken);

                _cache.Invalidate();
            }
            catch
            {
                // Don't leave an orphan file behind if the insert failed.
                _imageService.DeleteImage(slider.ImageUrl);
                throw;
            }

            return slider;
        }


        // =====================================================
        // UPDATE SLIDER
        // =====================================================

        public async Task UpdateSlider(
            int id,
            sliderDto dto,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(dto);

            var slider = await _context.Sliders
                .FirstOrDefaultAsync(
                    s => s.Id == id,
                    cancellationToken);

            if (slider is null)
                throw new KeyNotFoundException("السلايدر غير موجود");

            string? oldImageUrl = null;

            if (dto.Image is not null)
            {
                oldImageUrl = slider.ImageUrl;

                slider.ImageUrl = await _imageService.SaveImageAsync(
                    dto.Image,
                    ImageFolder,
                    cancellationToken);
            }

            try
            {
                await _context.SaveChangesAsync(cancellationToken);

                _cache.Invalidate();
            }
            catch
            {
                // Database update failed: remove the newly saved image.
                if (dto.Image is not null)
                    _imageService.DeleteImage(slider.ImageUrl);

                throw;
            }

            // Delete the old image only after the DB update succeeded.
            _imageService.DeleteImage(oldImageUrl);
        }
    }
}
