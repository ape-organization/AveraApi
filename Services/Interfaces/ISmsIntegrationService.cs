using PharmacyAPI.Models.RequestsModels;

namespace PharmacyAPI.Services.Interfaces
{
    public interface ISmsIntegrationService
    {
        Task<SmsResponse> SendOtpAsync(
            string phoneNumber,
            CancellationToken cancellationToken = default);

        OtpVerificationResult VerifyOtp(
            string phoneNumber,
            string enteredOtp);

        Task<SmsResponse> SendMessageAsync(
            string phoneNumber,
            string message,
            CancellationToken cancellationToken = default);

        Task<SmsCostResponse> getTotalCostAsync(
            CancellationToken cancellationToken = default);
    }
}
