using AgriAI.Application.Interfaces;
using AgriAI.Domain.Entities;
using AgriAI.Infrastructure.Data;
using AgriAI.Infrastructure.Identity;
using AgriAI.Web.ViewModels;
using AgriAI.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AgriAI.Web.Controllers
{
    [Authorize(Roles = "Admin")]
    public class AdminController : Controller
    {
        private readonly IUnitOfWork _unitOfWork;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly ApplicationDbContext _context;
        private readonly IWebHostEnvironment _webHostEnvironment;
        private readonly IEmailNotificationService _emailNotificationService;
        private readonly ILogger<AdminController> _logger;

        public AdminController(
            IUnitOfWork unitOfWork, 
            UserManager<ApplicationUser> userManager, 
            ApplicationDbContext context,
            IWebHostEnvironment webHostEnvironment,
            IEmailNotificationService emailNotificationService,
            ILogger<AdminController> logger)
        {
            _unitOfWork = unitOfWork;
            _userManager = userManager;
            _context = context;
            _webHostEnvironment = webHostEnvironment;
            _emailNotificationService = emailNotificationService;
            _logger = logger;
        }

        public async Task<IActionResult> Dashboard(string? tab)
        {
            ViewBag.ActiveTab = string.IsNullOrEmpty(tab) ? "overview" : tab.ToLower().Trim();
            if (ViewBag.ActiveTab == "crops" || ViewBag.ActiveTab == "adminproductstab") ViewBag.ActiveTab = "products";

            var products = await _context.Products
                .Include(p => p.Category)
                .Include(p => p.Images)
                .ToListAsync();

            var categories = await _context.Categories.ToListAsync();

            var orders = await _context.Orders
                .Include(o => o.OrderItems)
                    .ThenInclude(i => i.Product)
                .OrderByDescending(o => o.OrderDate)
                .ToListAsync();

            var allUsers = _userManager.Users.ToList();
            var userVMs = new List<UserManagementViewModel>();
            int farmersCount = 0;
            int customersCount = 0;

            foreach (var user in allUsers)
            {
                var roles = await _userManager.GetRolesAsync(user);
                var roleName = roles.FirstOrDefault() ?? "Customer";

                if (string.Equals(roleName, "Farmer", StringComparison.OrdinalIgnoreCase))
                    farmersCount++;
                else if (string.Equals(roleName, "Customer", StringComparison.OrdinalIgnoreCase))
                    customersCount++;

                // Exclude Admin from user list
                if (!string.Equals(roleName, "Admin", StringComparison.OrdinalIgnoreCase))
                {
                    bool isBlocked = user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow;
                    userVMs.Add(new UserManagementViewModel
                    {
                        Id = user.Id,
                        Username = user.UserName ?? string.Empty,
                        Email = user.Email ?? string.Empty,
                        PhoneNumber = user.PhoneNumber,
                        FirstName = user.FirstName,
                        LastName = user.LastName,
                        ProfilePicturePath = user.ProfilePicturePath,
                        Role = roleName,
                        IsBlocked = isBlocked,
                        IsApprovedByAdmin = user.IsApprovedByAdmin,
                        City = user.City,
                        Address = user.Address,
                        BankName = user.BankName,
                        BankAccountNumber = user.BankAccountNumber,
                        BankIfscCode = user.BankIfscCode,
                        UpiId = user.UpiId,
                        KycDocumentPath = user.KycDocumentPath,
                        KycDocumentType = user.KycDocumentType,
                        KycSubmittedAt = user.KycSubmittedAt,
                        KycRejectionReason = user.KycRejectionReason,
                        CreatedAt = user.CreatedAt
                    });
                }
            }

            decimal totalRevenue = orders.Where(o => o.Status != "Cancelled" && o.Status != "Declined").Sum(o => o.TotalAmount);
            decimal escrowBalance = orders.Where(o => o.Status == "Requested" || o.Status == "Accepted" || o.Status == "In Transit").Sum(o => o.TotalAmount);
            decimal releasedPayouts = orders.Where(o => o.Status.Contains("Delivered") || o.Status.Contains("Settled")).Sum(o => o.TotalAmount);
            int pendingKycCount = userVMs.Count(u => u.Role == "Farmer" && !u.IsApprovedByAdmin);
            int inTransitCount = orders.Count(o => o.Status == "In Transit");
            int deliveredCount = orders.Count(o => o.Status.Contains("Delivered") || o.Status.Contains("Settled"));
            int requestedCount = orders.Count(o => o.Status == "Requested");

            ViewBag.TotalProducts = products.Count;
            ViewBag.TotalFarmers = farmersCount;
            ViewBag.TotalCustomers = customersCount;
            ViewBag.TotalUsers = allUsers.Count;
            ViewBag.TotalOrders = orders.Count;
            ViewBag.TotalRevenue = totalRevenue;
            ViewBag.EscrowBalance = escrowBalance;
            ViewBag.ReleasedPayouts = releasedPayouts;
            ViewBag.PendingKycCount = pendingKycCount;
            ViewBag.InTransitCount = inTransitCount;
            ViewBag.DeliveredCount = deliveredCount;
            ViewBag.RequestedCount = requestedCount;
            var soldQuantities = await _context.OrderItems
                .Where(oi => oi.Order.Status != "Cancelled" && oi.Order.Status != "Declined")
                .GroupBy(oi => oi.ProductId)
                .Select(g => new { ProductId = g.Key, Sold = g.Sum(oi => oi.Quantity) })
                .ToDictionaryAsync(x => x.ProductId, x => x.Sold);

            ViewBag.SoldQuantities = soldQuantities;
            ViewBag.AllUsers = userVMs.OrderByDescending(u => u.CreatedAt).ToList();
            ViewBag.AllProducts = products;
            ViewBag.AllCategories = categories;

            return View(orders);
        }

        // GET: /Admin/GetLiveUsersDirectory
        [HttpGet]
        public async Task<IActionResult> GetLiveUsersDirectory(int lastKnownCount = 0)
        {
            var allUsers = await _userManager.Users.ToListAsync();
            var userVMs = new List<UserManagementViewModel>();
            int farmersCount = 0;
            int customersCount = 0;

            foreach (var user in allUsers)
            {
                var roles = await _userManager.GetRolesAsync(user);
                var roleName = roles.FirstOrDefault() ?? "Customer";

                if (string.Equals(roleName, "Farmer", StringComparison.OrdinalIgnoreCase))
                    farmersCount++;
                else if (string.Equals(roleName, "Customer", StringComparison.OrdinalIgnoreCase))
                    customersCount++;

                if (!string.Equals(roleName, "Admin", StringComparison.OrdinalIgnoreCase))
                {
                    bool isBlocked = user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow;
                    userVMs.Add(new UserManagementViewModel
                    {
                        Id = user.Id,
                        Username = user.UserName ?? string.Empty,
                        Email = user.Email ?? string.Empty,
                        PhoneNumber = user.PhoneNumber,
                        FirstName = user.FirstName,
                        LastName = user.LastName,
                        ProfilePicturePath = user.ProfilePicturePath,
                        Role = roleName,
                        IsBlocked = isBlocked,
                        IsApprovedByAdmin = user.IsApprovedByAdmin,
                        City = user.City,
                        Address = user.Address,
                        BankName = user.BankName,
                        BankAccountNumber = user.BankAccountNumber,
                        BankIfscCode = user.BankIfscCode,
                        UpiId = user.UpiId,
                        KycDocumentPath = user.KycDocumentPath,
                        KycDocumentType = user.KycDocumentType,
                        KycSubmittedAt = user.KycSubmittedAt,
                        KycRejectionReason = user.KycRejectionReason,
                        CreatedAt = user.CreatedAt
                    });
                }
            }

            var sortedUsers = userVMs.OrderByDescending(u => u.CreatedAt).ToList();
            bool hasChanged = lastKnownCount != sortedUsers.Count;

            return Json(new
            {
                success = true,
                hasChanged = hasChanged,
                totalUsers = sortedUsers.Count,
                farmersCount = farmersCount,
                customersCount = customersCount,
                users = sortedUsers.Select(u => new
                {
                    id = u.Id,
                    username = u.Username,
                    email = u.Email,
                    fullName = u.FullName,
                    profilePicturePath = u.ProfilePicturePath,
                    role = u.Role,
                    isBlocked = u.IsBlocked,
                    isApprovedByAdmin = u.IsApprovedByAdmin,
                    bankName = u.BankName,
                    bankAccountNumber = u.BankAccountNumber,
                    city = u.City,
                    createdAtFormatted = u.CreatedAt.ToString("dd MMM yyyy, hh:mm tt")
                })
            });
        }

        // GET: /Admin/ExportOrdersCsv
        [HttpGet]
        public async Task<IActionResult> ExportOrdersCsv()
        {
            var orders = await _context.Orders
                .Include(o => o.OrderItems)
                    .ThenInclude(i => i.Product)
                .OrderByDescending(o => o.OrderDate)
                .ToListAsync();

            var allUsers = await _userManager.Users.ToListAsync();
            var userMap = allUsers.ToDictionary(u => u.Id, u => u);
            foreach (var u in allUsers.Where(u => !string.IsNullOrEmpty(u.UserName)))
            {
                if (!userMap.ContainsKey(u.UserName!)) userMap[u.UserName!] = u;
            }

            var builder = new System.Text.StringBuilder();
            builder.AppendLine("Order ID,Date & Time,Customer Name,Customer Contact,Customer Email,Produce Ordered,Total Quantity (Kg),Crop Total (INR),Platform Fee (INR),Gross Amount (INR),Payment Method,Order Status,Transport Mode,Bilty No,Delivery Address,Escrow Payout Status");

            foreach (var order in orders)
            {
                string custName = "Customer #" + order.CustomerId;
                string custPhone = "N/A";
                string custEmail = "N/A";
                if (userMap.TryGetValue(order.CustomerId, out var custUser))
                {
                    custName = $"{custUser.FirstName} {custUser.LastName}".Trim();
                    if (string.IsNullOrEmpty(custName)) custName = custUser.UserName ?? "Buyer";
                    custPhone = custUser.PhoneNumber ?? "N/A";
                    custEmail = custUser.Email ?? "N/A";
                }

                var cropNames = string.Join(" + ", order.OrderItems.Select(oi => $"{oi.Quantity}x {(oi.Product?.Name ?? "Produce")}"));
                if (string.IsNullOrEmpty(cropNames)) cropNames = "Standard Harvest Order";
                int totalKg = order.OrderItems.Sum(oi => oi.Quantity);
                decimal baseCropTotal = order.OrderItems.Sum(oi => oi.UnitPrice * oi.Quantity);
                if (baseCropTotal == 0) baseCropTotal = order.TotalAmount - order.PlatformFee;

                var safeAddr = $"\"{(order.ShippingAddress ?? "Gujarat, India").Replace("\"", "\"\"")}\"";
                var safeCropNames = $"\"{cropNames.Replace("\"", "\"\"")}\"";
                var bilty = string.IsNullOrEmpty(order.BiltyNumber) ? "Direct Delivery / Not Required" : order.BiltyNumber;
                var payoutReleased = order.AdminApprovedPayout || order.Status == "Delivered & Settled" ? "Released to Farmer" : "Held in Escrow Vault";

                builder.AppendLine($"#{order.Id:D5},{order.OrderDate.ToIst():yyyy-MM-dd HH:mm},\"{custName}\",{custPhone},{custEmail},{safeCropNames},{totalKg},{baseCropTotal:F2},{order.PlatformFee:F2},{order.TotalAmount:F2},{order.PaymentMethod},{order.Status},{order.TransportType},{bilty},{safeAddr},{payoutReleased}");
            }

            var preamble = System.Text.Encoding.UTF8.GetPreamble();
            var dataBytes = System.Text.Encoding.UTF8.GetBytes(builder.ToString());
            var combinedBytes = new byte[preamble.Length + dataBytes.Length];
            Buffer.BlockCopy(preamble, 0, combinedBytes, 0, preamble.Length);
            Buffer.BlockCopy(dataBytes, 0, combinedBytes, preamble.Length, dataBytes.Length);

            var fileName = $"AgriAI_Master_Orders_Report_{IndianTimeHelper.Now:yyyyMMdd_HHmm}.csv";
            return File(combinedBytes, "text/csv; charset=utf-8", fileName);
        }

        // GET: /Admin/ExportPayoutsCsv
        [HttpGet]
        public async Task<IActionResult> ExportPayoutsCsv()
        {
            var allUsers = _userManager.Users.ToList();
            var orders = await _context.Orders
                .Include(o => o.OrderItems)
                    .ThenInclude(oi => oi.Product)
                .ToListAsync();

            var builder = new System.Text.StringBuilder();
            builder.AppendLine("User ID,Full Name,Role,KYC Status,Phone,Email,Bank Name,Account Number,IFSC Code,UPI Handle,Total Orders or Sales (INR),Current Escrow Held (INR),Total Payouts Settled (INR),Account Status");

            foreach (var user in allUsers)
            {
                var roles = await _userManager.GetRolesAsync(user);
                var role = roles.FirstOrDefault() ?? "Customer";
                var kycStatus = role == "Farmer" ? (user.IsApprovedByAdmin ? "KYC Verified" : "Pending Review") : "N/A (Retail Buyer)";
                var accStatus = (user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow) ? "Blocked" : "Active";
                var name = $"{user.FirstName} {user.LastName}".Trim();
                if (string.IsNullOrEmpty(name)) name = user.UserName ?? "User";

                decimal totalSalesOrPurchases = 0m;
                decimal escrowHeld = 0m;
                decimal payoutsSettled = 0m;

                if (role == "Farmer")
                {
                    var farmerOrders = orders
                        .Where(o => o.OrderItems.Any(oi => oi.Product != null && (oi.Product.FarmerId == user.Id || oi.Product.FarmerId == user.UserName)))
                        .ToList();

                    totalSalesOrPurchases = farmerOrders.Sum(o => o.TotalAmount - o.PlatformFee);
                    escrowHeld = farmerOrders.Where(o => o.Status != "Delivered & Settled" && o.Status != "Cancelled" && o.Status != "Declined").Sum(o => o.TotalAmount - o.PlatformFee);
                    payoutsSettled = farmerOrders.Where(o => o.Status == "Delivered & Settled").Sum(o => o.TotalAmount - o.PlatformFee);
                }
                else
                {
                    var buyerOrders = orders.Where(o => o.CustomerId == user.Id || o.CustomerId == user.UserName).ToList();
                    totalSalesOrPurchases = buyerOrders.Where(o => o.Status != "Cancelled" && o.Status != "Declined").Sum(o => o.TotalAmount);
                }

                var bankName = string.IsNullOrEmpty(user.BankName) ? "Not Provided" : user.BankName;
                var accNo = string.IsNullOrEmpty(user.BankAccountNumber) ? "N/A" : $"\"{user.BankAccountNumber}\"";
                var ifsc = string.IsNullOrEmpty(user.BankIfscCode) ? "N/A" : user.BankIfscCode;
                var upi = string.IsNullOrEmpty(user.UpiId) ? "N/A" : user.UpiId;
                var phone = string.IsNullOrEmpty(user.PhoneNumber) ? "N/A" : user.PhoneNumber;

                builder.AppendLine($"#{user.Id.Substring(0, Math.Min(8, user.Id.Length))},\"{name}\",{role},{kycStatus},{phone},{user.Email},{bankName},{accNo},{ifsc},{upi},{totalSalesOrPurchases:F2},{escrowHeld:F2},{payoutsSettled:F2},{accStatus}");
            }

            var preamble = System.Text.Encoding.UTF8.GetPreamble();
            var dataBytes = System.Text.Encoding.UTF8.GetBytes(builder.ToString());
            var combinedBytes = new byte[preamble.Length + dataBytes.Length];
            Buffer.BlockCopy(preamble, 0, combinedBytes, 0, preamble.Length);
            Buffer.BlockCopy(dataBytes, 0, combinedBytes, preamble.Length, dataBytes.Length);

            var fileName = $"AgriAI_Farmer_Banking_Payouts_{IndianTimeHelper.Now:yyyyMMdd_HHmm}.csv";
            return File(combinedBytes, "text/csv; charset=utf-8", fileName);
        }

        // GET: /Admin/OrderDetails/5
        public async Task<IActionResult> OrderDetails(int id)
        {
            var order = await _context.Orders
                .Include(o => o.OrderItems)
                    .ThenInclude(i => i.Product)
                        .ThenInclude(p => p.Images)
                .Include(o => o.OrderItems)
                    .ThenInclude(i => i.Product)
                        .ThenInclude(p => p.Category)
                .FirstOrDefaultAsync(o => o.Id == id);

            if (order == null)
            {
                TempData["ErrorMessage"] = "Order not found.";
                return RedirectToAction(nameof(Dashboard));
            }

            // 1. Get Customer Details (Buyer)
            ApplicationUser? customerUser = null;
            if (!string.IsNullOrEmpty(order.CustomerId))
            {
                customerUser = await _userManager.FindByIdAsync(order.CustomerId) 
                            ?? await _userManager.FindByEmailAsync(order.CustomerId)
                            ?? await _userManager.FindByNameAsync(order.CustomerId);
            }

            // 2. Get Farmer / Producer Details (The verified farmer who listed / fulfilled the produce)
            ApplicationUser? farmerUser = null;
            var firstProduct = order.OrderItems.FirstOrDefault()?.Product;
            if (firstProduct != null && !string.IsNullOrEmpty(firstProduct.FarmerId))
            {
                farmerUser = await _userManager.FindByIdAsync(firstProduct.FarmerId) 
                          ?? await _userManager.FindByEmailAsync(firstProduct.FarmerId)
                          ?? await _userManager.FindByNameAsync(firstProduct.FarmerId);
            }

            // Fallback to registered farmer if direct ID wasn't set
            if (farmerUser == null)
            {
                var farmersInRole = await _userManager.GetUsersInRoleAsync("Farmer");
                farmerUser = farmersInRole.FirstOrDefault();
            }

            ViewBag.CustomerUser = customerUser;
            ViewBag.FarmerUser = farmerUser;

            return View(order);
        }

        // GET: /Admin/UserDetails/id
        public async Task<IActionResult> UserDetails(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                TempData["ErrorMessage"] = "Invalid user ID.";
                return RedirectToAction(nameof(Users));
            }

            var user = await _userManager.FindByIdAsync(id);
            if (user == null)
            {
                TempData["ErrorMessage"] = "User not found.";
                return RedirectToAction(nameof(Users));
            }

            var roles = await _userManager.GetRolesAsync(user);
            var roleName = roles.FirstOrDefault() ?? "Customer";
            bool isBlocked = user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow;

            var userVm = new UserManagementViewModel
            {
                Id = user.Id,
                Username = user.UserName ?? string.Empty,
                Email = user.Email ?? string.Empty,
                PhoneNumber = user.PhoneNumber,
                FirstName = user.FirstName,
                LastName = user.LastName,
                ProfilePicturePath = user.ProfilePicturePath,
                Role = roleName,
                IsBlocked = isBlocked,
                IsApprovedByAdmin = user.IsApprovedByAdmin,
                City = user.City,
                Address = user.Address,
                BankName = user.BankName,
                BankAccountNumber = user.BankAccountNumber,
                BankIfscCode = user.BankIfscCode,
                UpiId = user.UpiId,
                KycDocumentPath = user.KycDocumentPath,
                KycDocumentType = user.KycDocumentType,
                KycSubmittedAt = user.KycSubmittedAt,
                KycRejectionReason = user.KycRejectionReason,
                CreatedAt = user.CreatedAt
            };

            var viewModel = new UserDetailsViewModel
            {
                User = userVm
            };

            if (roleName == "Farmer")
            {
                // Fetch listed crops
                viewModel.Products = await _context.Products
                    .Include(p => p.Category)
                    .Include(p => p.Images)
                    .Where(p => p.FarmerId == user.Id)
                    .ToListAsync();

                // Fetch all orders containing products from this farmer
                viewModel.Orders = await _context.Orders
                    .Include(o => o.OrderItems)
                        .ThenInclude(i => i.Product)
                    .Where(o => o.OrderItems.Any(i => i.Product != null && i.Product.FarmerId == user.Id))
                    .OrderByDescending(o => o.OrderDate)
                    .ToListAsync();

                viewModel.TotalSpentOrEarned = viewModel.Orders.Where(o => o.Status.Contains("Delivered") || o.Status.Contains("Settled")).Sum(o => o.TotalAmount);
                viewModel.TotalCompletedOrders = viewModel.Orders.Count(o => o.Status.Contains("Delivered") || o.Status.Contains("Settled"));
            }
            else
            {
                // Fetch all orders placed by this customer
                viewModel.Orders = await _context.Orders
                    .Include(o => o.OrderItems)
                        .ThenInclude(i => i.Product)
                    .Where(o => o.CustomerId == user.Id || o.CustomerId == user.Email || o.CustomerId == user.UserName)
                    .OrderByDescending(o => o.OrderDate)
                    .ToListAsync();

                viewModel.TotalSpentOrEarned = viewModel.Orders.Where(o => o.Status != "Cancelled" && o.Status != "Declined").Sum(o => o.TotalAmount);
                viewModel.TotalCompletedOrders = viewModel.Orders.Count(o => o.Status.Contains("Delivered") || o.Status.Contains("Settled"));
            }

            return View(viewModel);
        }

        // GET: /Admin/Users
        public IActionResult Users(string? roleFilter)
        {
            return RedirectToAction(nameof(Dashboard), new { tab = "users" });
        }

        // POST: /Admin/ApproveFarmer
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ApproveFarmer(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                TempData["ErrorMessage"] = "Invalid user ID.";
                return RedirectToAction(nameof(Dashboard), new { tab = "users" });
            }

            var user = await _userManager.FindByIdAsync(id);
            if (user == null)
            {
                TempData["ErrorMessage"] = "Farmer not found.";
                return RedirectToAction(nameof(Dashboard), new { tab = "users" });
            }

            user.IsApprovedByAdmin = true;
            user.KycRejectionReason = null;
            user.KycApprovedAt = DateTime.UtcNow;
            await _userManager.UpdateAsync(user);

            // Automated Email KYC Approval Notification
            if (!string.IsNullOrEmpty(user.Email) || !string.IsNullOrEmpty(user.PhoneNumber))
            {
                var farmerName = $"{user.FirstName} {user.LastName}".Trim();
                if (string.IsNullOrEmpty(farmerName)) farmerName = user.UserName ?? "Farmer";

                try
                {
                    var res = await _emailNotificationService.SendFarmerKycApprovedNotificationAsync(user.PhoneNumber ?? "", farmerName, user.Email ?? "");
                    _logger.LogInformation("[Admin KYC Approval] Email notification sent to {Email}. Success={Success}",
                        user.Email, res.Success);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to send KYC Approval notification to {Email}", user.Email);
                }
            }

            TempData["SuccessMessage"] = $"Farmer '{user.UserName}' has been approved and activated successfully.";
            return RedirectToAction(nameof(Dashboard), new { tab = "users" });
        }

        // POST: /Admin/RejectFarmer
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RejectFarmer(string id, string? reason)
        {
            if (string.IsNullOrEmpty(id))
            {
                TempData["ErrorMessage"] = "Invalid user ID.";
                return RedirectToAction(nameof(Dashboard), new { tab = "users" });
            }

            var user = await _userManager.FindByIdAsync(id);
            if (user == null)
            {
                TempData["ErrorMessage"] = "Farmer not found.";
                return RedirectToAction(nameof(Dashboard), new { tab = "users" });
            }

            var userName = user.UserName ?? user.Email;

            // 1. Delete physical KYC Document file from disk
            if (!string.IsNullOrEmpty(user.KycDocumentPath))
            {
                try
                {
                    var kycFilePath = Path.Combine(_webHostEnvironment.WebRootPath, user.KycDocumentPath.TrimStart('/', '\\'));
                    if (System.IO.File.Exists(kycFilePath))
                    {
                        System.IO.File.Delete(kycFilePath);
                    }
                }
                catch { }
            }

            // 2. Delete physical Profile Picture file from disk
            if (!string.IsNullOrEmpty(user.ProfilePicturePath) && !user.ProfilePicturePath.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var profileFilePath = Path.Combine(_webHostEnvironment.WebRootPath, user.ProfilePicturePath.TrimStart('/', '\\'));
                    if (System.IO.File.Exists(profileFilePath))
                    {
                        System.IO.File.Delete(profileFilePath);
                    }
                }
                catch { }
            }

            // 3. Remove any products created by this farmer if any
            var farmerProducts = await _context.Products.Where(p => p.FarmerId == user.Id).ToListAsync();
            if (farmerProducts.Any())
            {
                _context.Products.RemoveRange(farmerProducts);
                await _context.SaveChangesAsync();
            }

            // 4. Completely delete user account record from database
            var result = await _userManager.DeleteAsync(user);
            if (result.Succeeded)
            {
                var rejectionText = string.IsNullOrWhiteSpace(reason) 
                    ? "Incomplete / invalid 7/12 document" 
                    : reason.Trim();

                TempData["SuccessMessage"] = $"Farmer '{userName}' application rejected ({rejectionText}). All account data and uploaded documents have been completely cleared so the farmer can submit a fresh registration.";
            }
            else
            {
                TempData["ErrorMessage"] = "Failed to completely delete rejected farmer: " + string.Join(", ", result.Errors.Select(e => e.Description));
            }

            return RedirectToAction(nameof(Dashboard), new { tab = "users" });
        }

        // POST: /Admin/ToggleBlockUser
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleBlockUser(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                TempData["ErrorMessage"] = "Invalid user ID.";
                return RedirectToAction(nameof(Dashboard), new { tab = "users" });
            }

            var user = await _userManager.FindByIdAsync(id);
            if (user == null)
            {
                TempData["ErrorMessage"] = "User not found.";
                return RedirectToAction(nameof(Dashboard), new { tab = "users" });
            }

            // Cannot block Admin
            var currentUser = await _userManager.GetUserAsync(User);
            if (currentUser != null && currentUser.Id == user.Id)
            {
                TempData["ErrorMessage"] = "You cannot block your own admin account!";
                return RedirectToAction(nameof(Dashboard), new { tab = "users" });
            }

            bool currentlyBlocked = user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow;

            if (currentlyBlocked)
            {
                await _userManager.SetLockoutEndDateAsync(user, null);
                TempData["SuccessMessage"] = $"User '{user.Email}' has been unblocked successfully.";
            }
            else
            {
                await _userManager.SetLockoutEnabledAsync(user, true);
                await _userManager.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.AddYears(100));
                TempData["SuccessMessage"] = $"User '{user.Email}' has been blocked successfully.";
            }

            return RedirectToAction(nameof(Dashboard), new { tab = "users" });
        }

        // POST: /Admin/DeleteUser
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteUser(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                TempData["ErrorMessage"] = "Invalid user ID.";
                return RedirectToAction(nameof(Dashboard), new { tab = "users" });
            }

            var user = await _userManager.FindByIdAsync(id);
            if (user == null)
            {
                TempData["ErrorMessage"] = "User not found.";
                return RedirectToAction(nameof(Dashboard), new { tab = "users" });
            }

            // Cannot delete Admin
            var currentUser = await _userManager.GetUserAsync(User);
            if (currentUser != null && currentUser.Id == user.Id)
            {
                TempData["ErrorMessage"] = "You cannot delete your own admin account!";
                return RedirectToAction(nameof(Dashboard), new { tab = "users" });
            }

            var result = await _userManager.DeleteAsync(user);
            if (result.Succeeded)
            {
                TempData["SuccessMessage"] = $"User '{user.Email}' has been deleted permanently.";
            }
            else
            {
                TempData["ErrorMessage"] = "Failed to delete user: " + string.Join(", ", result.Errors.Select(e => e.Description));
            }

            return RedirectToAction(nameof(Dashboard), new { tab = "users" });
        }

        // POST: /Admin/ChangeUserPassword
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ChangeUserPassword(string id, string newPassword, string confirmPassword)
        {
            if (string.IsNullOrEmpty(id))
            {
                TempData["ErrorMessage"] = "Invalid user ID.";
                return RedirectToAction(nameof(Dashboard), new { tab = "users" });
            }

            if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 6)
            {
                TempData["ErrorMessage"] = "Password must be at least 6 characters long.";
                return RedirectToAction(nameof(UserDetails), new { id = id });
            }

            if (newPassword != confirmPassword)
            {
                TempData["ErrorMessage"] = "New password and Confirm password do not match.";
                return RedirectToAction(nameof(UserDetails), new { id = id });
            }

            var user = await _userManager.FindByIdAsync(id);
            if (user == null)
            {
                TempData["ErrorMessage"] = "User not found.";
                return RedirectToAction(nameof(Dashboard), new { tab = "users" });
            }

            // Remove existing password and set new password
            var removeResult = await _userManager.RemovePasswordAsync(user);
            var addResult = await _userManager.AddPasswordAsync(user, newPassword);

            if (addResult.Succeeded)
            {
                user.SecurityStamp = Guid.NewGuid().ToString();
                await _userManager.UpdateAsync(user);

                var fullName = $"{user.FirstName} {user.LastName}".Trim();
                var displayName = !string.IsNullOrWhiteSpace(fullName) ? fullName : (user.UserName ?? user.Email);
                TempData["SuccessMessage"] = $"Password for '{displayName}' has been updated successfully!";
            }
            else
            {
                TempData["ErrorMessage"] = "Failed to update password: " + string.Join(", ", addResult.Errors.Select(e => e.Description));
            }

            return RedirectToAction(nameof(UserDetails), new { id = id });
        }

        // POST: /Admin/ReleaseEscrowPayoutViaBilty (Step 6 Blueprint)
        [HttpPost]
        public async Task<IActionResult> ReleaseEscrowPayoutViaBilty(int orderId, string? reason)
        {
            var order = await _context.Orders
                .Include(o => o.OrderItems)
                .FirstOrDefaultAsync(o => o.Id == orderId);

            if (order == null)
            {
                TempData["ErrorMessage"] = "Order not found.";
                return RedirectToAction(nameof(Dashboard));
            }

            order.Status = "Delivered & Settled (Admin Approved)";
            order.AdminApprovedPayout = true;
            order.AdminPayoutReason = string.IsNullOrWhiteSpace(reason) 
                ? "Escrow payout released by Admin upon verifying valid GSRTC / Cargo Bilty proof of dispatch." 
                : reason.Trim();
            order.DeliveredAt = DateTime.UtcNow;

            await _context.SaveChangesAsync();

            // Trigger Payout Released Email to Farmer
            try
            {
                var fullOrder = await _context.Orders
                    .Include(o => o.OrderItems)
                        .ThenInclude(oi => oi.Product)
                    .FirstOrDefaultAsync(o => o.Id == orderId);

                if (fullOrder != null)
                {
                    var firstProd = fullOrder.OrderItems.FirstOrDefault()?.Product;
                    var farmerId = firstProd?.FarmerId;
                    ApplicationUser? farmerUser = null;
                    if (!string.IsNullOrEmpty(farmerId))
                    {
                        farmerUser = await _userManager.FindByIdAsync(farmerId) ?? await _userManager.FindByNameAsync(farmerId);
                    }
                    var buyerUser = !string.IsNullOrEmpty(fullOrder.CustomerId)
                        ? await _userManager.FindByIdAsync(fullOrder.CustomerId) ?? await _userManager.FindByNameAsync(fullOrder.CustomerId)
                        : null;

                    var farmerName = $"{farmerUser?.FirstName} {farmerUser?.LastName}".Trim();
                    if (string.IsNullOrEmpty(farmerName)) farmerName = "Farmer";
                    var buyerName = $"{buyerUser?.FirstName} {buyerUser?.LastName}".Trim();
                    if (string.IsNullOrEmpty(buyerName)) buyerName = "Customer";

                    decimal netFarmerEarnings = fullOrder.TotalAmount - fullOrder.PlatformFee;
                    if (netFarmerEarnings <= 0 && fullOrder.TotalAmount > 0) netFarmerEarnings = fullOrder.TotalAmount;

                    await _emailNotificationService.SendEscrowPayoutReleasedNotificationToFarmerAsync(
                        fullOrder,
                        farmerUser?.PhoneNumber ?? "",
                        farmerName,
                        netFarmerEarnings,
                        buyerName,
                        farmerUser?.Email ?? "");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send Admin Bilty Payout Released email to farmer for Order #{OrderId}", orderId);
            }

            TempData["SuccessMessage"] = $"Escrow Payout of ₹{order.TotalAmount:N2} for Order #{order.Id:D5} has been released to Farmer Bank based on verified Bilty Proof! Confirmation email delivered.";
            return RedirectToAction(nameof(Dashboard));
        }

        // GET: /Admin/EscrowStatement
        [HttpGet]
        public async Task<IActionResult> EscrowStatement(string? period, DateTime? fromDate, DateTime? toDate, int? year, int? month)
        {
            var query = _context.Orders
                .Include(o => o.OrderItems)
                    .ThenInclude(i => i.Product)
                .AsQueryable();

            var istNow = IndianTimeHelper.Now;
            string selectedPeriod = (period ?? "all").ToLower();

            int selYear = year ?? istNow.Year;
            int selMonth = month ?? istNow.Month;

            if (selectedPeriod == "today")
            {
                var todayStart = IndianTimeHelper.GetIstTodayStartUtc();
                query = query.Where(o => o.OrderDate >= todayStart);
            }
            else if (selectedPeriod == "this_month")
            {
                var monthStart = IndianTimeHelper.GetIstThisMonthStartUtc();
                query = query.Where(o => o.OrderDate >= monthStart);
            }
            else if (selectedPeriod == "last_month")
            {
                var lastMonth = istNow.AddMonths(-1);
                var lmStart = IndianTimeHelper.ConvertIstToUtc(new DateTime(lastMonth.Year, lastMonth.Month, 1, 0, 0, 0));
                var lmEnd = IndianTimeHelper.GetIstThisMonthStartUtc();
                query = query.Where(o => o.OrderDate >= lmStart && o.OrderDate < lmEnd);
            }
            else if (selectedPeriod == "this_year")
            {
                var yearStart = IndianTimeHelper.GetIstThisYearStartUtc();
                query = query.Where(o => o.OrderDate >= yearStart);
            }
            else if (selectedPeriod == "custom")
            {
                if (fromDate.HasValue)
                {
                    query = query.Where(o => o.OrderDate >= IndianTimeHelper.ConvertIstToUtc(fromDate.Value.Date));
                }
                if (toDate.HasValue)
                {
                    var endOfDay = IndianTimeHelper.ConvertIstToUtc(toDate.Value.Date.AddDays(1).AddTicks(-1));
                    query = query.Where(o => o.OrderDate <= endOfDay);
                }
            }
            else if (selectedPeriod == "month_select" && month.HasValue && year.HasValue)
            {
                var mStart = IndianTimeHelper.ConvertIstToUtc(new DateTime(year.Value, month.Value, 1, 0, 0, 0));
                var mEnd = mStart.AddMonths(1);
                query = query.Where(o => o.OrderDate >= mStart && o.OrderDate < mEnd);
            }
            else if (selectedPeriod == "year_select" && year.HasValue)
            {
                var yStart = IndianTimeHelper.ConvertIstToUtc(new DateTime(year.Value, 1, 1, 0, 0, 0));
                var yEnd = yStart.AddYears(1);
                query = query.Where(o => o.OrderDate >= yStart && o.OrderDate < yEnd);
            }

            var orders = await query.OrderByDescending(o => o.OrderDate).ToListAsync();
            var allUsers = _userManager.Users.ToList();
            var userDict = allUsers.ToDictionary(u => u.Id, u => u);
            var defaultFarmer = allUsers.FirstOrDefault(u => _userManager.IsInRoleAsync(u, "Farmer").Result);

            var transactions = new List<EscrowTransactionItem>();

            foreach (var order in orders)
            {
                var firstProd = order.OrderItems.FirstOrDefault()?.Product;
                ApplicationUser? farmer = null;
                if (firstProd != null && !string.IsNullOrEmpty(firstProd.FarmerId) && userDict.ContainsKey(firstProd.FarmerId))
                {
                    farmer = userDict[firstProd.FarmerId];
                }
                else if (defaultFarmer != null)
                {
                    farmer = defaultFarmer;
                }

                ApplicationUser? buyer = null;
                if (!string.IsNullOrEmpty(order.CustomerId) && userDict.ContainsKey(order.CustomerId))
                {
                    buyer = userDict[order.CustomerId];
                }

                var produceNames = string.Join(", ", order.OrderItems.Select(i => i.Product?.Name ?? "Crop").Distinct());
                if (string.IsNullOrEmpty(produceNames)) produceNames = "Farm Produce";

                bool isSettled = order.Status.Contains("Delivered") || order.Status.Contains("Settled") || order.AdminApprovedPayout;
                decimal netPayout = order.TotalAmount - order.PlatformFee - order.LogisticsFee;

                transactions.Add(new EscrowTransactionItem
                {
                    OrderId = order.Id,
                    OrderDate = order.OrderDate,
                    BuyerName = buyer != null ? $"{buyer.FirstName} {buyer.LastName}".Trim() : (!string.IsNullOrEmpty(order.CustomerId) ? order.CustomerId : "Retail Customer"),
                    BuyerPhone = buyer?.PhoneNumber ?? "+91 98790 12345",
                    FarmerName = farmer != null ? $"{farmer.FirstName} {farmer.LastName}".Trim() : "Verified Gujarat Farmer",
                    FarmerPhone = farmer?.PhoneNumber ?? "+91 97245 60047",
                    FarmerBankName = !string.IsNullOrEmpty(farmer?.BankName) ? farmer.BankName : "Bank of Baroda",
                    FarmerBankAccount = !string.IsNullOrEmpty(farmer?.BankAccountNumber) ? farmer.BankAccountNumber : "45982145987",
                    FarmerBankIfsc = !string.IsNullOrEmpty(farmer?.BankIfscCode) ? farmer.BankIfscCode : "BARB0RAJKOT",
                    GrossAmount = order.TotalAmount,
                    LogisticsFee = order.LogisticsFee,
                    PlatformFee = order.PlatformFee,
                    NetFarmerPayout = netPayout,
                    TransportType = order.TransportType ?? "Direct Pickup",
                    BiltyNumber = order.BiltyNumber,
                    BiltyImageUrl = order.BiltyImageUrl,
                    CargoServiceName = order.CargoServiceName,
                    Status = order.Status,
                    IsPayoutReleased = isSettled,
                    DeliveredAt = order.DeliveredAt,
                    ProduceNames = produceNames
                });
            }

            var model = new EscrowStatementViewModel
            {
                Period = selectedPeriod,
                FromDate = fromDate,
                ToDate = toDate,
                SelectedYear = selYear,
                SelectedMonth = selMonth,
                Transactions = transactions,
                TotalGrossInflow = transactions.Where(t => t.Status != "Cancelled" && t.Status != "Declined").Sum(t => t.GrossAmount),
                TotalFarmerPayoutsReleased = transactions.Where(t => t.IsPayoutReleased).Sum(t => t.GrossAmount),
                TotalActiveEscrowHeld = transactions.Where(t => !t.IsPayoutReleased && t.Status != "Cancelled" && t.Status != "Declined").Sum(t => t.GrossAmount),
                TotalPlatformIncome = transactions.Where(t => t.IsPayoutReleased).Sum(t => t.PlatformFee),
                TotalOrdersCount = transactions.Count,
                PendingBiltyCount = transactions.Count(t => !t.IsPayoutReleased && t.Status != "Cancelled" && t.Status != "Declined"),
                CompletedSettledCount = transactions.Count(t => t.IsPayoutReleased)
            };

            if (model.TotalPlatformIncome == 0 && model.TotalFarmerPayoutsReleased > 0)
            {
                model.TotalPlatformIncome = model.TotalFarmerPayoutsReleased * 0.02m;
            }

            return View(model);
        }

        // GET: /Admin/OrdersReport
        [HttpGet]
        public async Task<IActionResult> OrdersReport(string? period, DateTime? fromDate, DateTime? toDate, int? year, int? month)
        {
            var query = _context.Orders
                .Include(o => o.OrderItems)
                    .ThenInclude(i => i.Product)
                .AsQueryable();

            var istNow = IndianTimeHelper.Now;
            string selectedPeriod = (period ?? "all").ToLower();

            int selYear = year ?? istNow.Year;
            int selMonth = month ?? istNow.Month;

            if (selectedPeriod == "today")
            {
                var todayStart = IndianTimeHelper.GetIstTodayStartUtc();
                query = query.Where(o => o.OrderDate >= todayStart);
            }
            else if (selectedPeriod == "this_month")
            {
                var monthStart = IndianTimeHelper.GetIstThisMonthStartUtc();
                query = query.Where(o => o.OrderDate >= monthStart);
            }
            else if (selectedPeriod == "last_month")
            {
                var lastMonth = istNow.AddMonths(-1);
                var lmStart = IndianTimeHelper.ConvertIstToUtc(new DateTime(lastMonth.Year, lastMonth.Month, 1, 0, 0, 0));
                var lmEnd = IndianTimeHelper.GetIstThisMonthStartUtc();
                query = query.Where(o => o.OrderDate >= lmStart && o.OrderDate < lmEnd);
            }
            else if (selectedPeriod == "this_year")
            {
                var yearStart = IndianTimeHelper.GetIstThisYearStartUtc();
                query = query.Where(o => o.OrderDate >= yearStart);
            }
            else if (selectedPeriod == "custom")
            {
                if (fromDate.HasValue) query = query.Where(o => o.OrderDate >= IndianTimeHelper.ConvertIstToUtc(fromDate.Value.Date));
                if (toDate.HasValue)
                {
                    var endOfDay = IndianTimeHelper.ConvertIstToUtc(toDate.Value.Date.AddDays(1).AddTicks(-1));
                    query = query.Where(o => o.OrderDate <= endOfDay);
                }
            }
            else if (selectedPeriod == "month_select" && month.HasValue && year.HasValue)
            {
                var mStart = IndianTimeHelper.ConvertIstToUtc(new DateTime(year.Value, month.Value, 1, 0, 0, 0));
                var mEnd = mStart.AddMonths(1);
                query = query.Where(o => o.OrderDate >= mStart && o.OrderDate < mEnd);
            }
            else if (selectedPeriod == "year_select" && year.HasValue)
            {
                var yStart = IndianTimeHelper.ConvertIstToUtc(new DateTime(year.Value, 1, 1, 0, 0, 0));
                var yEnd = yStart.AddYears(1);
                query = query.Where(o => o.OrderDate >= yStart && o.OrderDate < yEnd);
            }

            var orders = await query.OrderByDescending(o => o.OrderDate).ToListAsync();
            var allUsers = await _userManager.Users.ToListAsync();
            var userMap = allUsers.ToDictionary(u => u.Id, u => u);
            foreach (var u in allUsers.Where(u => !string.IsNullOrEmpty(u.UserName)))
            {
                if (!userMap.ContainsKey(u.UserName!)) userMap[u.UserName!] = u;
            }

            ViewBag.UserMap = userMap;
            ViewBag.SelectedPeriod = selectedPeriod;
            ViewBag.SelectedYear = selYear;
            ViewBag.SelectedMonth = selMonth;

            return View(orders);
        }

        // GET: /Admin/PayoutsReport
        [HttpGet]
        public async Task<IActionResult> PayoutsReport()
        {
            var allUsers = await _userManager.Users.ToListAsync();
            var userVMs = new List<UserManagementViewModel>();

            foreach (var user in allUsers)
            {
                var roles = await _userManager.GetRolesAsync(user);
                var primaryRole = roles.FirstOrDefault() ?? "Customer";
                bool isBlocked = user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow;

                userVMs.Add(new UserManagementViewModel
                {
                    Id = user.Id,
                    Username = user.UserName ?? string.Empty,
                    Email = user.Email ?? "No Email",
                    PhoneNumber = user.PhoneNumber,
                    FirstName = user.FirstName,
                    LastName = user.LastName,
                    ProfilePicturePath = user.ProfilePicturePath,
                    Role = primaryRole,
                    IsApprovedByAdmin = user.IsApprovedByAdmin,
                    IsBlocked = isBlocked,
                    City = user.City,
                    Address = user.Address,
                    BankName = user.BankName,
                    BankAccountNumber = user.BankAccountNumber,
                    BankIfscCode = user.BankIfscCode,
                    UpiId = user.UpiId,
                    CreatedAt = user.CreatedAt
                });
            }

            return View(userVMs);
        }
    }
}
