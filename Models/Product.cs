namespace PharmacyAPI.Models
{
    public class Product
    {
        public int Id { get; set; }

        public string NameEn { get; set; } = string.Empty;

        public string? DescriptionEn { get; set; }
        public string NameAr { get; set; } = string.Empty;

        public string? DescriptionAr { get; set; }

        // =====================================================
        // PRICE & STOCK
        // =====================================================

        public decimal Price { get; set; }
        public decimal ActualPrice { get; set; }

        public int StockQuantity { get; set; }

        /// <summary>
        /// Whether the client can order the product right now. Calculated,
        /// never set by hand (see StockService.RefreshStockStatus):
        ///   IsAvailable && (AlwaysAvailable || remaining stock > 0)
        /// </summary>
        public bool IsInStock { get; set; } = true;

        /// <summary>
        /// Admin switch: false takes the product off sale whatever the
        /// stock, even when it is always available.
        /// </summary>
        public bool IsAvailable { get; set; } = true;

        /// <summary>
        /// Never marked out of stock and can be ordered even when the
        /// remaining stock is zero (remaining may go negative).
        /// </summary>
        public bool AlwaysAvailable { get; set; } = false;

        public string? ImageUrl { get; set; }

        public bool IsDeleted { get; set; } = false;


        // =====================================================
        // DISCOUNT
        // =====================================================

        /// <summary>
        /// Discount percentage.
        /// Example: 20 means 20%
        /// </summary>
        public decimal DiscountPercentage { get; set; } = 0;

        /// <summary>
        /// The product's own discount from before a brand discount was
        /// applied; restored when the brand discount is removed.
        /// Null = the product isn't under a brand discount.
        /// </summary>
        public decimal? DiscountBeforeBrandDiscount { get; set; }


        /// <summary>
        /// Indicates whether the product currently has a discount.
        /// </summary>
        public bool HasDiscount =>
            DiscountPercentage > 0;


        /// <summary>
        /// Final price after applying the discount.
        /// This is calculated and NOT stored in the database.
        /// </summary>
        public decimal DiscountedPrice =>
            DiscountPercentage > 0
                ? Price - (Price * DiscountPercentage / 100)
                : Price;


        // =====================================================
        // BRAND
        // =====================================================

        public int BrandId { get; set; }

        public Brand? Brand { get; set; }


        // =====================================================
        // SUBCATEGORIES
        // =====================================================

        public ICollection<SubCategory> SubCategories { get; set; }
            = new List<SubCategory>();


        // =====================================================
        // ORDER ITEMS
        // =====================================================

        public ICollection<OrderItem> OrderItems { get; set; }
            = new List<OrderItem>();
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}