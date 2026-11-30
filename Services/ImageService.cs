using PharmacyAPI.Services.Interfaces;

namespace PharmacyAPI.Services
{
    public class ImageService : IImageService
    {
        private const string DefaultUploadPath = "/var/www/uploads/E_Commerce";

        // Public URL prefix that maps to _uploadPath (see UseStaticFiles in Program.cs).
        private const string PublicUrlPrefix = "/uploads/E_Commerce/";

        private static readonly HashSet<string> AllowedExtensions =
        [
            ".jpg",
            ".jpeg",
            ".png",
            ".webp",
            ".jfif"
        ];

        private readonly string _uploadPath;
        private readonly ILogger<ImageService> _logger;

        public ImageService(
            IConfiguration configuration,
            ILogger<ImageService> logger)
        {
            _uploadPath = Path.GetFullPath(
                    configuration["FileStorage:UploadPath"] ?? DefaultUploadPath)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            _logger = logger;
        }

        public async Task<string> SaveImageAsync(
            IFormFile image,
            string folder,
            CancellationToken cancellationToken = default)
        {
            if (image == null || image.Length == 0)
                throw new ArgumentException("الصوره مطلوبه");

            var extension = Path.GetExtension(image.FileName)
                .ToLowerInvariant();

            if (!AllowedExtensions.Contains(extension))
                throw new ArgumentException("نوع الصوره ليس متوافر");

            if (extension == ".jfif")
                extension = ".jpg";

            var folderPath = Path.Combine(_uploadPath, folder);

            Directory.CreateDirectory(folderPath);

            var fileName = $"{Guid.NewGuid():N}{extension}";

            var filePath = Path.Combine(folderPath, fileName);

            // useAsync makes CopyToAsync do real async I/O instead of
            // blocking a thread-pool thread on each write.
            await using var stream = new FileStream(
                filePath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 81920,
                useAsync: true);

            await image.CopyToAsync(stream, cancellationToken);

            return $"{PublicUrlPrefix}{folder}/{fileName}";
        }

        public void DeleteImage(string? imageUrl)
        {
            if (string.IsNullOrWhiteSpace(imageUrl))
                return;

            try
            {
                var relativePath = imageUrl.StartsWith(
                        PublicUrlPrefix,
                        StringComparison.OrdinalIgnoreCase)
                    ? imageUrl[PublicUrlPrefix.Length..]
                    : imageUrl.TrimStart('/', '\\');

                var filePath = Path.GetFullPath(
                    Path.Combine(_uploadPath, relativePath));

                // Never delete anything outside the upload folder
                // (e.g. a crafted "../../" URL).
                if (!filePath.StartsWith(
                        _uploadPath + Path.DirectorySeparatorChar,
                        StringComparison.OrdinalIgnoreCase))
                {
                    _logger.LogWarning(
                        "Refused to delete image outside upload folder: {ImageUrl}",
                        imageUrl);

                    return;
                }

                if (File.Exists(filePath))
                    File.Delete(filePath);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Failed to delete image: {ImageUrl}",
                    imageUrl);
            }
        }
    }
}
