namespace PharmacyAPI.Models.RequestsModels
{
    /// <summary>
    /// One sender-id entry returned by the SMS provider (GET api/users/me/sender-ids).
    /// <see cref="Credit"/> is the remaining balance of that sender.
    /// </summary>
    public class SmsCostResponse
    {
        public int Id { get; set; }

        public string Name { get; set; } = string.Empty;

        public decimal Credit { get; set; }

        public List<string> Services { get; set; } = new();
    }
}
