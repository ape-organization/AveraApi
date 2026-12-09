namespace PharmacyAPI.Models.RequestsModels
{
    /// <summary>Provider response to "send OTP".</summary>
    public class OtpSendResponse
    {
        public string OtpId { get; set; } = string.Empty;

        public string Phone { get; set; } = string.Empty;

        public string SenderId { get; set; } = string.Empty;

        public string AppName { get; set; } = string.Empty;

        public DateTimeOffset ExpiresAt { get; set; }

        public string Status { get; set; } = string.Empty;

        public string? Error { get; set; }
    }

    /// <summary>Provider response to "verify OTP". Status: verified | pending | expired | locked.</summary>
    public class OtpVerifyResponse
    {
        public string OtpId { get; set; } = string.Empty;

        public bool Verified { get; set; }

        public string Status { get; set; } = string.Empty;

        public int AttemptsLeft { get; set; }

        public string? Message { get; set; }
    }
}
