namespace PharmacyAPI.Models
{
    public class OrderItem
    {
        public int Id { get; set; }

        public int OrderId { get; set; }

        public Order Order { get; set; } = null!;

        public int ProductId { get; set; }

        public Product Product { get; set; } = null!;

        public int Quantity { get; set; }

        public decimal UnitPrice { get; set; }

        // Cost price at the time of the order. Never serialized: the
        // order entity is returned to the (anonymous) customer who
        // placed it, and the cost must stay hidden from customers.
        [System.Text.Json.Serialization.JsonIgnore]
        public decimal ActualPrice { get; set; }
    }
}
