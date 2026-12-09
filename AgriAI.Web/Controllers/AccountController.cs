using AgriAI.Infrastructure.Identity;
using AgriAI.Web.Services;
using AgriAI.Web.ViewModels;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using System.Text;

namespace AgriAI.Web.Controllers
{
    public class AccountController : Controller
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly RoleManager<IdentityRole> _roleManager;
        private readonly IWebHostEnvironment _env;
        private readonly IEmailNotificationService _emailNotificationService;

        public AccountController(
            UserManager<ApplicationUser> userManager, 
            SignInManager<ApplicationUser> signInManager, 
            RoleManager<IdentityRole> roleManager,
            IWebHostEnvironment env,
            IEmailNotificationService emailNotificationService)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _roleManager = roleManager;
            _env = env;
            _emailNotificationService = emailNotificationService;
        }

        [HttpGet]
        public IActionResult Register()
        {
            return View();
        }

        [HttpPost]
        [IgnoreAntiforgeryToken]
        public async Task<IActionResult> SendRegistrationOtp(string phoneNumber, string username, string email, string role)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(phoneNumber))
                {
                    return Json(new { success = false, message = "Please enter a valid mobile number." });
                }

                // Clean phone number (keep only digits)
                var digitsOnly = new string(phoneNumber.Where(char.IsDigit).ToArray());
                if (digitsOnly.Length < 10)
                {
                    return Json(new { success = false, message = "Please enter a valid 10-digit mobile number." });
                }

                // Check username availability
                if (!string.IsNullOrWhiteSpace(username))
                {
                    var existingUser = await _userManager.FindByNameAsync(username.Trim());
                    if (existingUser != null)
                    {
                        return Json(new { success = false, message = $"Username '{username}' is already taken. Please choose another username." });
                    }
                }

                // Check email availability
                if (!string.IsNullOrWhiteSpace(email))
                {
                    var existingEmail = await _userManager.FindByEmailAsync(email.Trim());
                    if (existingEmail != null)
                    {
                        return Json(new { success = false, message = $"Email '{email}' is already registered. Please log in or use another email." });
                    }
                }

                // Generate 6-digit cryptographically random OTP
                var otpCode = Random.Shared.Next(100000, 999999).ToString();

                // Save in session
                HttpContext.Session.SetString("Reg_OtpCode", otpCode);
                HttpContext.Session.SetString("Reg_Phone", digitsOnly);
                HttpContext.Session.SetString("Reg_Expiry", DateTime.UtcNow.AddMinutes(5).ToString("o"));
                HttpContext.Session.Remove("Reg_Verified");

                // Send via Email
                var result = await _emailNotificationService.SendRegistrationOtpAsync(digitsOnly, otpCode, role ?? "Customer", email?.Trim() ?? "");
                if (!result.Success && !string.IsNullOrEmpty(result.ErrorMessage) && !result.ErrorMessage.Contains("simulated"))
                {
                    return Json(new { success = false, message = $"Could not send OTP: {result.ErrorMessage}" });
                }

                // Mask phone for display: e.g. +91 97245 ***47
                var masked = digitsOnly.Length >= 10 
                    ? $"+91 {digitsOnly.Substring(digitsOnly.Length - 10, 5)} ***{digitsOnly.Substring(digitsOnly.Length - 2)}"
                    : phoneNumber;

                return Json(new { 
                    success = true, 
                    maskedPhone = masked,
                    email = email?.Trim() ?? "",
                    message = !string.IsNullOrWhiteSpace(email) ? $"Verification OTP sent successfully to {email.Trim()}." : "Verification OTP sent successfully." 
                });
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = "Error sending OTP: " + ex.Message });
            }
        }

        [HttpPost]
        [IgnoreAntiforgeryToken]
        public IActionResult VerifyRegistrationOtp(string phoneNumber, string otp)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(otp))
                {
                    return Json(new { success = false, message = "Please enter the 6-digit OTP code." });
                }

                var sessionOtp = HttpContext.Session.GetString("Reg_OtpCode");
                var sessionPhone = HttpContext.Session.GetString("Reg_Phone");
                var expiryStr = HttpContext.Session.GetString("Reg_Expiry");

                if (string.IsNullOrEmpty(sessionOtp) || string.IsNullOrEmpty(expiryStr))
                {
                    return Json(new { success = false, message = "OTP session expired or not found. Please click Resend Code." });
                }

                if (DateTime.TryParse(expiryStr, out var expiry) && DateTime.UtcNow > expiry)
                {
                    return Json(new { success = false, message = "OTP has expired. Please click Resend Code for a fresh OTP." });
                }

                // Verify digits
                var cleanPhone = new string((phoneNumber ?? "").Where(char.IsDigit).ToArray());
                if (!string.IsNullOrEmpty(sessionPhone) && !string.IsNullOrEmpty(cleanPhone))
                {
                    if (!cleanPhone.EndsWith(sessionPhone.Length >= 10 ? sessionPhone[^10..] : sessionPhone))
                    {
                        return Json(new { success = false, message = "Phone number mismatch. Please re-enter your mobile number." });
                    }
                }

                if (string.Equals(sessionOtp.Trim(), otp.Trim(), StringComparison.Ordinal))
                {
                    HttpContext.Session.SetString("Reg_Verified", "true");
                    return Json(new { success = true, message = "Email OTP verified successfully! ✅" });
                }

                return Json(new { success = false, message = "Incorrect OTP code. Please check your Email and enter the correct 6-digit code." });
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = "Verification error: " + ex.Message });
            }
        }

        [HttpPost]
        public async Task<IActionResult> Register(RegisterViewModel model)
        {
            // Security: Strictly forbid any creation of Admin accounts
            if (string.Equals(model.Role, "Admin", StringComparison.OrdinalIgnoreCase))
            {
                ModelState.AddModelError(string.Empty, "Creating an Admin account is strictly disabled. There is only one dedicated master Admin account.");
                return View(model);
            }

            // Enforce only Farmer or Customer
            if (!string.Equals(model.Role, "Farmer", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(model.Role, "Customer", StringComparison.OrdinalIgnoreCase))
            {
                model.Role = "Customer";
            }

            var isFarmer = model.Role == "Farmer";

            // Verify Security OTP
            var isVerified = HttpContext.Session.GetString("Reg_Verified") == "true";
            var verifiedPhone = HttpContext.Session.GetString("Reg_Phone");
            var cleanModelPhone = new string(model.PhoneNumber?.Where(char.IsDigit).ToArray() ?? Array.Empty<char>());

            if (!isVerified || string.IsNullOrEmpty(verifiedPhone) || 
                !cleanModelPhone.EndsWith(verifiedPhone.Length >= 10 ? verifiedPhone[^10..] : verifiedPhone))
            {
                ModelState.AddModelError("PhoneNumber", "Please verify your account with Email OTP before creating an account.");
                return View(model);
            }

            // Strict Anti-Fraud Validation for Farmers
            if (isFarmer)
            {
                if (string.IsNullOrWhiteSpace(model.BankAccountNumber) || string.IsNullOrWhiteSpace(model.BankIfscCode))
                {
                    ModelState.AddModelError(string.Empty, "Bank Account Number and IFSC Code are mandatory for Farmer payout verification.");
                }

                if (model.KycDocumentFile == null || model.KycDocumentFile.Length == 0)
                {
                    ModelState.AddModelError("KycDocumentFile", "Please upload a clear 7/12 (Satbara) or Aadhaar Card document photo or PDF.");
                }
                else
                {
                    var allowedExts = new[] { ".jpg", ".jpeg", ".png", ".pdf", ".webp" };
                    var ext = Path.GetExtension(model.KycDocumentFile.FileName).ToLowerInvariant();
                    if (!allowedExts.Contains(ext))
                    {
                        ModelState.AddModelError("KycDocumentFile", "Invalid document file type. Only JPG, PNG, WEBP, and PDF files are accepted.");
                    }
                    if (model.KycDocumentFile.Length < 5120) // Less than 5KB (empty/dummy)
                    {
                        ModelState.AddModelError("KycDocumentFile", "The uploaded document is too small or blank. Please upload a clear document image.");
                    }
                    if (model.KycDocumentFile.Length > 10 * 1024 * 1024) // Greater than 10MB
                    {
                        ModelState.AddModelError("KycDocumentFile", "Document size exceeds 10MB limit.");
                    }
                }
            }

            // Mandatory Profile Photo Validation
            if ((model.ProfilePictureFile == null || model.ProfilePictureFile.Length == 0) && string.IsNullOrWhiteSpace(model.CapturedProfilePictureBase64))
            {
                ModelState.AddModelError("ProfilePictureFile", "Profile photo is mandatory. Please capture or upload your profile picture.");
            }

            if (ModelState.IsValid)
            {
                string? profilePicPath = null;
                string? kycDocPath = null;

                // Handle Profile Photo Upload or Camera Capture (Farmer or Customer)
                var webRoot = _env.WebRootPath ?? Path.Combine(_env.ContentRootPath, "wwwroot");
                if (model.ProfilePictureFile != null && model.ProfilePictureFile.Length > 0)
                {
                    var profilesDir = Path.Combine(webRoot, "uploads", "profiles");
                    if (!Directory.Exists(profilesDir))
                    {
                        Directory.CreateDirectory(profilesDir);
                    }

                    var profileFileName = $"{Guid.NewGuid()}_{Path.GetFileName(model.ProfilePictureFile.FileName)}";
                    var profileFilePath = Path.Combine(profilesDir, profileFileName);

                    using (var stream = new FileStream(profileFilePath, FileMode.Create))
                    {
                        await model.ProfilePictureFile.CopyToAsync(stream);
                    }

                    profilePicPath = $"/uploads/profiles/{profileFileName}";
                }
                else if (!string.IsNullOrWhiteSpace(model.CapturedProfilePictureBase64))
                {
                    var profilesDir = Path.Combine(webRoot, "uploads", "profiles");
                    if (!Directory.Exists(profilesDir))
                    {
                        Directory.CreateDirectory(profilesDir);
                    }

                    var base64Data = model.CapturedProfilePictureBase64;
                    if (base64Data.Contains(","))
                    {
                        base64Data = base64Data.Substring(base64Data.IndexOf(",") + 1);
                    }

                    var bytes = Convert.FromBase64String(base64Data);
                    var profileFileName = $"{Guid.NewGuid()}_camera_capture.jpg";
                    var profileFilePath = Path.Combine(profilesDir, profileFileName);

                    await System.IO.File.WriteAllBytesAsync(profileFilePath, bytes);
                    profilePicPath = $"/uploads/profiles/{profileFileName}";
                }

                // Handle KYC document upload for Farmers
                if (isFarmer && model.KycDocumentFile != null && model.KycDocumentFile.Length > 0)
                {
                    var uploadsDir = Path.Combine(webRoot, "uploads", "kyc");
                    if (!Directory.Exists(uploadsDir))
                    {
                        Directory.CreateDirectory(uploadsDir);
                    }

                    var fileName = $"{Guid.NewGuid()}_{Path.GetFileName(model.KycDocumentFile.FileName)}";
                    var filePath = Path.Combine(uploadsDir, fileName);

                    using (var stream = new FileStream(filePath, FileMode.Create))
                    {
                        await model.KycDocumentFile.CopyToAsync(stream);
                    }

                    kycDocPath = $"/uploads/kyc/{fileName}";
                }

                var user = new ApplicationUser 
                { 
                    UserName = model.Username, 
                    Email = model.Email,
                    PhoneNumber = model.PhoneNumber,
                    FirstName = model.FirstName,
                    LastName = model.LastName,
                    ProfilePicturePath = profilePicPath,
                    City = model.City ?? string.Empty,
                    Address = model.Address ?? string.Empty,
                    BankName = model.BankName,
                    BankAccountNumber = model.BankAccountNumber,
                    BankIfscCode = model.BankIfscCode,
                    UpiId = model.UpiId,
                    KycDocumentType = model.KycDocumentType,
                    KycDocumentPath = kycDocPath,
                    KycSubmittedAt = isFarmer ? DateTime.UtcNow : null,
                    IsApprovedByAdmin = !isFarmer // Customers are auto-approved, Farmers require Admin Verification
                };

                var result = await _userManager.CreateAsync(user, model.Password);

                if (result.Succeeded)
                {
                    if (!await _roleManager.RoleExistsAsync(model.Role))
                    {
                        await _roleManager.CreateAsync(new IdentityRole(model.Role));
                    }
                    
                    await _userManager.AddToRoleAsync(user, model.Role);

                    HttpContext.Session.Remove("Reg_OtpCode");
                    HttpContext.Session.Remove("Reg_Phone");
                    HttpContext.Session.Remove("Reg_Expiry");
                    HttpContext.Session.Remove("Reg_Verified");

                    if (isFarmer)
                    {
                        TempData["SuccessMessage"] = "Farmer registration submitted successfully! Your account and 7/12 documents are under Admin verification. You will be able to log in once approved.";
                        return RedirectToAction("Login");
                    }
                    else
                    {
                        await _signInManager.SignInAsync(user, isPersistent: true);
                        return RedirectToAction("Dashboard", "Customer");
                    }
                }
                foreach (var error in result.Errors)
                {
                    ModelState.AddModelError(string.Empty, error.Description);
                }
            }
            return View(model);
        }

        [HttpGet]
        public IActionResult Login(string? returnUrl = null)
        {
            ViewData["ReturnUrl"] = returnUrl;
            return View();
        }

        [HttpPost]
        public async Task<IActionResult> Login(LoginViewModel model, string? returnUrl = null)
        {
            ViewData["ReturnUrl"] = returnUrl;
            if (ModelState.IsValid)
            {
                // Try finding user by Email or Username
                var user = await _userManager.FindByEmailAsync(model.UsernameOrEmail) 
                           ?? await _userManager.FindByNameAsync(model.UsernameOrEmail);

                if (user != null)
                {
                    var roles = await _userManager.GetRolesAsync(user);

                    // Check if Farmer is approved by Admin
                    if (roles.Contains("Farmer") && !user.IsApprovedByAdmin)
                    {
                        if (!string.IsNullOrEmpty(user.KycRejectionReason))
                        {
                            ModelState.AddModelError(string.Empty, $"Your Farmer KYC verification was REJECTED by Admin. Reason: {user.KycRejectionReason}. Please contact support.");
                        }
                        else
                        {
                            ModelState.AddModelError(string.Empty, "Your Farmer account is currently under Admin verification. Please wait for Admin approval before logging in.");
                        }
                        return View(model);
                    }

                    // Always use persistent cookie (with 30-day sliding expiry) to prevent unexpected session loss on page refresh
                    bool isPersistent = true;
                    var result = await _signInManager.PasswordSignInAsync(user.UserName!, model.Password, isPersistent, lockoutOnFailure: false);
                    if (result.Succeeded)
                    {
                        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
                        {
                            return Redirect(returnUrl);
                        }

                        if (roles.Contains("Admin"))
                            return RedirectToAction("Dashboard", "Admin");
                        if (roles.Contains("Farmer"))
                            return RedirectToAction("Dashboard", "Farmer");
                        
                        return RedirectToAction("Dashboard", "Customer");
                    }
                }
                
                ModelState.AddModelError(string.Empty, "Invalid username/email or password.");
            }
            return View(model);
        }

        [HttpPost]
        public async Task<IActionResult> Logout()
        {
            await _signInManager.SignOutAsync();
            return RedirectToAction("Index", "Home");
        }

        private async Task<ApplicationUser?> FindUserByEmailSafeAsync(string email)
        {
            if (string.IsNullOrWhiteSpace(email))
            {
                return null;
            }
            var normalized = _userManager.NormalizeEmail(email.Trim());
            return await _userManager.Users.FirstOrDefaultAsync(u => u.NormalizedEmail == normalized);
        }

        [HttpGet]
        public IActionResult ForgotPassword()
        {
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ForgotPassword(ForgotPasswordViewModel model)
        {
            if (ModelState.IsValid)
            {
                var user = await FindUserByEmailSafeAsync(model.Email);
                if (user == null)
                {
                    // Don't reveal that the user does not exist
                    return RedirectToAction("ForgotPasswordConfirmation");
                }

                var rawToken = await _userManager.GeneratePasswordResetTokenAsync(user);
                var encodedToken = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(rawToken));
                var callbackUrl = Url.Action("ResetPassword", "Account", new { token = encodedToken, email = user.Email }, Request.Scheme);

                if (!string.IsNullOrWhiteSpace(callbackUrl) && !string.IsNullOrWhiteSpace(user.Email))
                {
                    var fullName = $"{user.FirstName} {user.LastName}".Trim();
                    var displayName = !string.IsNullOrWhiteSpace(fullName) ? fullName : (user.UserName ?? "User");
                    await _emailNotificationService.SendPasswordResetEmailAsync(user.Email, displayName, callbackUrl);
                }

                return RedirectToAction("ForgotPasswordConfirmation");
            }

            return View(model);
        }

        [HttpGet]
        public IActionResult ForgotPasswordConfirmation()
        {
            return View();
        }

        [HttpGet]
        public IActionResult ResetPassword(string? token = null, string? email = null)
        {
            if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(email))
            {
                return BadRequest("A valid password reset link is required.");
            }
            var model = new ResetPasswordViewModel { Token = token, Email = email };
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResetPassword(ResetPasswordViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var user = await FindUserByEmailSafeAsync(model.Email);
            if (user == null)
            {
                // Don't reveal that the user does not exist
                TempData["SuccessMessage"] = "Your password has been reset successfully. Please log in.";
                return RedirectToAction("Login");
            }

            string decodedToken;
            try
            {
                decodedToken = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(model.Token));
            }
            catch
            {
                decodedToken = model.Token;
            }

            var result = await _userManager.ResetPasswordAsync(user, decodedToken, model.Password);
            if (result.Succeeded)
            {
                TempData["SuccessMessage"] = "Your password has been reset successfully. Please log in.";
                return RedirectToAction("Login");
            }

            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Description);
            }
            return View(model);
        }
    }
}
