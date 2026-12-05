namespace PharmacyAPI.Models
{
    public enum CashMovementType
    {
        /// <summary>Cash in hand when the system started.</summary>
        OpeningBalance,

        /// <summary>Owner puts money into the business.</summary>
        Deposit,

        /// <summary>Owner takes money out of the business.</summary>
        Withdrawal,

        /// <summary>Correction after counting the cash box (+ or -).</summary>
        Adjustment
    }

    /// <summary>
    /// A manual cash entry that isn't an order, a stock purchase
    /// or an expense. Amount is signed: money in is positive,
    /// money out is negative.
    /// </summary>
    public class CashMovement
    {
        public int Id { get; set; }

        public DateTime MovementDate { get; set; } = DateTime.UtcNow;

        public CashMovementType Type { get; set; }

        public decimal Amount { get; set; }

        public string? Notes { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
