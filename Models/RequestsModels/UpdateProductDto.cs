namespace PharmacyAPI.Models.RequestsModels
{
    public class UpdateProductDto
    {
        public string NameEn { get; set; } = string.Empty;

        public string? DescriptionEn { get; set; }
        public string NameAr { get; set; } = string.Empty;

        public string? DescriptionAr { get; set; }

        public decimal Price { get; set; }
        public decimal ActualPrice { get; set; }


        public int StockQuantity { get; set; }

        /// <summary>
        /// Null = keep the current value.
        /// </summary>
        public ProductAvailability? Availability { get; set; }

        public decimal DiscountPercentage { get; set; } = 0;

        public IFormFile? Image { get; set; }

        public int BrandId { get; set; }

        public List<int> SubCategoryIds { get; set; } = new();
    }
}