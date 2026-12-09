using AgriAI.Domain.Entities;

namespace AgriAI.Web.Services
{
    public interface IEmailNotificationService
    {
        Task<(bool Success, string MessageId, string ErrorMessage)> SendMessageAsync(string toPhoneNumber, string messageBody);
        
        // 1. New Order Notification to Farmer
        Task<(bool Success, string MessageId, string ErrorMessage)> SendOrderNotificationToFarmerAsync(
            Order order, string farmerPhone, string farmerName, string buyerName, decimal farmerEarnings, string buyerPhone = "", string farmerEmail = "");
        
        // 2. Order Confirmation to Buyer
        Task<(bool Success, string MessageId, string ErrorMessage)> SendOrderConfirmationToBuyerAsync(
            Order order, string buyerPhone, string buyerName, string farmerName, string farmerPhone = "", string pickupAddress = "", string buyerEmail = "");
        
        // 3. Produce Ready for Pickup Notification
        Task<(bool Success, string MessageId, string ErrorMessage)> SendProduceReadyNotificationAsync(
            Order order, string buyerPhone, string buyerName, string farmerName, string farmerPhone, string pickupAddress, string buyerEmail = "");
        
        // 4. Produce Dispatched via Bilty Logistics Notification
        Task<(bool Success, string MessageId, string ErrorMessage)> SendProduceDispatchedNotificationAsync(
            Order order, string buyerPhone, string buyerName, string farmerName, string farmerPhone, string cargoServiceName, string biltyNumber, string buyerEmail = "");
        
        // 5. Account Registration OTP
        Task<(bool Success, string MessageId, string ErrorMessage)> SendRegistrationOtpAsync(
            string phoneNumber, string otpCode, string role, string email = "");
            
        // 6. Farmer KYC Approved Notification by Admin
        Task<(bool Success, string MessageId, string ErrorMessage)> SendFarmerKycApprovedNotificationAsync(
            string farmerPhone, string farmerName, string farmerEmail = "");

        // 7. Customer Refund Notification
        Task<(bool Success, string MessageId, string ErrorMessage)> SendRefundNotificationToBuyerAsync(
            Order order, string buyerPhone, string buyerName, decimal refundAmount, string refundId, string cancelReason, string buyerEmail = "");

        // 8. Escrow Payout Released Notification to Farmer (When Delivery OTP is verified)
        Task<(bool Success, string MessageId, string ErrorMessage)> SendEscrowPayoutReleasedNotificationToFarmerAsync(
            Order order, string farmerPhone, string farmerName, decimal farmerEarnings, string buyerName, string farmerEmail = "");

        // 9. Password Reset Email Notification
        Task<(bool Success, string MessageId, string ErrorMessage)> SendPasswordResetEmailAsync(
            string toEmail, string userName, string resetLink);
    }
}
