using System.Text.Json.Serialization;

namespace PharmacyAPI.Models
{
    /// <summary>
    /// Whether the client can order the product. Set by the admin
    /// when adding or editing the product.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum ProductAvailability
    {
        /// <summary>
        /// Follows the real stock (received - sold): in stock while
        /// something remains.
        /// </summary>
        ByStock = 0,

        /// <summary>
        /// Always in stock and can be ordered even when the remaining
        /// stock is zero (remaining may go negative).
        /// </summary>
        AlwaysAvailable = 1,

        /// <summary>
        /// Off sale: never in stock, whatever the stock.
        /// </summary>
        Unavailable = 2
    }
}
