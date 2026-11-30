namespace PharmacyAPI.Services.Interfaces
{
    public interface IImageService
    {
        /// <summary>
        /// Saves the image under the given folder and returns its public URL
        /// (e.g. "/uploads/E_Commerce/products/abc.jpg").
        /// </summary>
        Task<string> SaveImageAsync(
            IFormFile image,
            string folder,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Deletes an image previously returned by <see cref="SaveImageAsync"/>.
        /// Never throws: a failed delete must not fail the calling operation.
        /// </summary>
        void DeleteImage(string? imageUrl);
    }
}
