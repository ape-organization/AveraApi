using System.Text.Json.Serialization;

namespace PharmacyAPI.Models.RequestsModels
{
    public class ProductResponseDto
    {
        public int Id { get; set; }

        public string NameAr { get; set; } = string.Empty;

        public string? DescriptionAr { get; set; }
        public string NameEn { get; set; } = string.Empty;

        public string? DescriptionEn { get; set; }

        public decimal Price { get; set; }
        // Cost price: only sent to logged-in (admin) callers,
        // see HideCostPriceFilter. Null = omitted from the JSON.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public decimal? ActualPrice { get; set; }

        public bool IsInStock { get; set; } = true;

        public bool IsAvailable { get; set; } = true;

        public bool AlwaysAvailable { get; set; }

        public decimal DiscountPercentage { get; set; }

        public int StockQuantity { get; set; }

        public string? ImageUrl { get; set; }

        // =========================
        // BRAND
        // =========================

        public int? BrandId { get; set; }

        public BrandResponseDto? Brand { get; set; }

        // =========================
        // SUBCATEGORIES
        // =========================
        public int? CategoryId { get; set; }
        public List<SubCategoryResponseDto> SubCategories { get; set; }
            = new();

        public ProductResponseDto WithoutCost()
        {
            var copy = (ProductResponseDto)MemberwiseClone();
            copy.ActualPrice = null;
            return copy;
        }
    }

    public class SubProductResponseDto
    {
        public int Id { get; set; }

        public string NameAr { get; set; } = string.Empty;

        public string NameEn { get; set; } = string.Empty;

   

        public decimal Price { get; set; }
        // Cost price: only sent to logged-in (admin) callers,
        // see HideCostPriceFilter. Null = omitted from the JSON.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public decimal? ActualPrice { get; set; }

        public bool IsInStock { get; set; } = true;

        public decimal DiscountPercentage { get; set; }



        public string? ImageUrl { get; set; }

        public BrandResponseDto? Brand { get; set; }
        public int? BrandId { get; set; }

        public SubProductResponseDto WithoutCost()
        {
            var copy = (SubProductResponseDto)MemberwiseClone();
            copy.ActualPrice = null;
            return copy;
        }
    }
    // =========================================================
    // BRAND RESPONSE
    // =========================================================

    public class BrandResponseDto
    {
        public int Id { get; set; }

        public string NameEn { get; set; } = string.Empty;
        public string NameAr { get; set; } = string.Empty;

        public string? ImageUrl { get; set; }
    }


    // =========================================================
    // SUBCATEGORY RESPONSE
    // =========================================================

    public class SubCategoryResponseDto
    {
        public int Id { get; set; }

        public string NameEn { get; set; } = string.Empty;
        public string NameAr { get; set; } = string.Empty;

        public int CategoryId { get; set; }

        public string CategoryNameAr { get; set; } = string.Empty;
        public string CategoryNameEn { get; set; } = string.Empty;
    }
}