namespace PharmacyAPI.Models.RequestsModels
{
    public class ProductDto
    {
        public int Id { get; set; }

        public string NameAr { get; set; } = string.Empty;

        public string? DescriptionAr { get; set; }
        public string NameEn { get; set; } = string.Empty;

        public string? DescriptionEn { get; set; }

        public decimal Price { get; set; }
        public decimal ActualPrice { get; set; }


        public int StockQuantity { get; set; }

        /// <summary>
        /// Response only: calculated from IsAvailable, AlwaysAvailable
        /// and the real stock. Ignored on input.
        /// </summary>
        public bool IsInStock { get; set; } = true;

        /// <summary>
        /// Admin switch: false takes the product off sale.
        /// </summary>
        public bool IsAvailable { get; set; } = true;

        /// <summary>
        /// Never shown as out of stock, even when the stock runs out.
        /// </summary>
        public bool AlwaysAvailable { get; set; } = false;

        public string? ImageUrl { get; set; }

        public IFormFile? Image { get; set; }

        public decimal DiscountPercentage { get; set; } = 0;

        public int BrandId { get; set; }

        public List<int> SubCategoryIds { get; set; } = new();
    }
}