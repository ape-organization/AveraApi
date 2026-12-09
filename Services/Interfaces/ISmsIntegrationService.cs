using PharmacyAPI.Models.RequestsModels;

namespace PharmacyAPI.Services.Interfaces
{
    public interface ISmsIntegrationService
    {
        Task<OtpSendResponse> SendOtpAsync(
            string phoneNumber,
            CancellationToken cancellationToken = default);

        Task<OtpVerificationResult> VerifyOtpAsync(
            string phoneNumber,
            string enteredOtp,
            CancellationToken cancellationToken = default);

        Task<SmsResponse> SendMessageAsync(
            string phoneNumber,
            string message,
            CancellationToken cancellationToken = default);

        Task<SmsCostResponse> getTotalCostAsync(
            CancellationToken cancellationToken = default);
    }
}
