namespace PharmacyAPI.Models.RequestsModels
{
    public class BrandDiscountRequest
    {
        /// <summary>
        /// Example: 20 means 20%.
        /// </summary>
        public decimal Percentage { get; set; }
    }

    public class BrandDiscountResultDto
    {
        public int BrandId { get; set; }

        public decimal Percentage { get; set; }

        /// <summary>
        /// False when at least one product would be sold below its
        /// cost; nothing was changed in that case.
        /// </summary>
        public bool Applied { get; set; }

        public string Message { get; set; } = string.Empty;

        /// <summary>
        /// Active products of the brand.
        /// </summary>
        public int ProductsCount { get; set; }

        /// <summary>
        /// The largest discount every product of the brand can take
        /// without being sold below cost.
        /// </summary>
        public decimal MaxDiscountWithoutLoss { get; set; }

        /// <summary>
        /// Products that would be sold below cost at this percentage.
        /// </summary>
        public List<BrandDiscountLossDto> LossProducts { get; set; } = new();
    }

    public class BrandDiscountLossDto
    {
        public int ProductId { get; set; }

        public string NameEn { get; set; } = string.Empty;

        public string NameAr { get; set; } = string.Empty;

        public decimal Price { get; set; }

        /// <summary>Cost price (ActualPrice).</summary>
        public decimal CostPrice { get; set; }

        public decimal PriceAfterDiscount { get; set; }

        /// <summary>How much below cost each piece would be sold.</summary>
        public decimal LossPerUnit { get; set; }

        public decimal MaxDiscountWithoutLoss { get; set; }
    }

    public class RemoveBrandDiscountResultDto
    {
        public int BrandId { get; set; }

        /// <summary>
        /// Products whose own previous discount was restored.
        /// </summary>
        public int ProductsRestored { get; set; }
    }
}
