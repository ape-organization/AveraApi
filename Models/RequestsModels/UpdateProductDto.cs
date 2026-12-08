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
        /// Admin switch: false takes the product off sale.
        /// Null = keep the current value.
        /// </summary>
        public bool? IsAvailable { get; set; }

        /// <summary>
        /// Never shown as out of stock, even when the stock runs out.
        /// </summary>
        public bool AlwaysAvailable { get; set; } = false;

        public decimal DiscountPercentage { get; set; } = 0;

        public IFormFile? Image { get; set; }

        public int BrandId { get; set; }

        public List<int> SubCategoryIds { get; set; } = new();
    }
}