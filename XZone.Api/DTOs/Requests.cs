using System.ComponentModel.DataAnnotations;
using XZone.Api.Models;

namespace XZone.Api.DTOs;

// ---------------- Auth ----------------
public record LoginRequest([Required, EmailAddress] string Email, [Required] string Password);

public record RegisterUserRequest(
    [Required, MaxLength(100)] string FullName,
    [Required, EmailAddress] string Email,
    [Required, MaxLength(20)] string Mobile,
    [Required, MinLength(6)] string Password,
    int? CountryId = null);

public record RegisterProviderRequest(
    [Required, MaxLength(150)] string BusinessName,
    [Required, MaxLength(100)] string OwnerName,
    [Required, EmailAddress] string Email,
    [Required, MaxLength(20)] string Mobile,
    [Required, MinLength(6)] string Password,
    [Range(1, int.MaxValue)] int CategoryId,
    [Range(1, int.MaxValue)] int CountryId,
    [Range(1, int.MaxValue)] int StateId,
    [Range(1, int.MaxValue)] int CityId,
    int? AreaId,
    [Required] string Address,
    double Latitude,
    double Longitude,
    string? Description);

/// <summary>CountryId (customers): which membership plans / currency they see; null leaves it unchanged.</summary>
public record UpdateProfileRequest([Required] string FullName, [Required] string Mobile, int? CountryId = null);

public record ChangePasswordRequest([Required] string CurrentPassword, [Required, MinLength(6)] string NewPassword);

public record ForgotPasswordRequest([Required, EmailAddress] string Email);

public record ResetPasswordRequest([Required, EmailAddress] string Email, [Required] string Code, [Required, MinLength(6)] string NewPassword);

// ---------------- Booking ----------------
/// <summary>Date = yyyy-MM-dd, StartTime/EndTime = HH:mm (provider local time).</summary>
public record QuoteRequest(int FacilityId, string Date, string StartTime, string EndTime, string? CouponCode);

public record CreateBookingRequest(
    int FacilityId,
    string Date,
    string StartTime,
    string EndTime,
    PaymentMethod PaymentMethod,
    string? CouponCode,
    string? Notes,
    int? Guests = null,
    DateOnly? DateOfBirth = null,
    bool AgeConfirmed = false);

public record CancelBookingRequest(string? Reason);

public record PayBookingRequest(string? CardHolder, string? CardLast4);

public record UpdateBookingStatusRequest(BookingStatus Status, string? Reason);

// ---------------- Reviews / complaints ----------------
public record CreateReviewRequest(int BookingId, [Range(1, 5)] int Rating, [MaxLength(1000)] string? Comment);

public record ReplyReviewRequest([Required] string Reply);

public record CreateComplaintRequest([Required] string Subject, [Required] string Description, int? ProviderId, int? BookingId);

public record UpdateComplaintRequest(ComplaintStatus Status, string? AdminResponse);

// ---------------- Provider portal ----------------
public record UpdateProviderProfileRequest(
    [Required] string BusinessName,
    [Required] string OwnerName,
    [Required] string Mobile,
    [Required, EmailAddress] string Email,
    string? Description,
    int CategoryId,
    int CountryId,
    int StateId,
    int CityId,
    int? AreaId,
    [Required] string Address,
    double Latitude,
    double Longitude);

public record FacilityRequest(
    [Required, MaxLength(100)] string Name,
    int CategoryId,
    string? Description,
    [Range(1, 10000)] int Capacity,
    [Range(0, 10000000)] decimal PricePerSlot,
    [Range(15, 1440)] int SlotDurationMinutes,
    string? Features,
    FacilityStatus Status);

/// <summary>OpenTime/CloseTime = HH:mm</summary>
public record AvailabilityItem(DayOfWeek DayOfWeek, string OpenTime, string CloseTime, bool IsClosed);

public record ClosureRequest(string Date, int? FacilityId, string? Reason, string? EndDate = null);

public record BulkDeleteClosuresRequest([Required] List<int> Ids);

public record SubscribeRequest(int PlanId);

/// <summary>Admin gives a plan; it stays active for the plan's own ActiveDays (Months is no longer used).</summary>
public record SetPlanRequest(int PlanId, int Months = 1);

// ---------------- Admin ----------------
public record RejectRequest(string? Reason);

public record CommissionRequest(decimal? CommissionPercent);

public record SettingsRequest([Range(0, 100)] decimal DefaultCommissionPercent, [Range(1, 1440)] int PendingPaymentHoldMinutes);

/// <summary>InrPerUnit: exchange rate, rupees for 1 unit of this currency (ignored for rupee countries).</summary>
public record CountryRequest([Required] string Name, [Required] string Code, [Required] string CurrencyCode, [Required] string CurrencySymbol, [Required] string Timezone, bool IsActive = true, decimal? InrPerUnit = null);

public record NamedRequest([Required] string Name, int ParentId);

public record SetActiveRequest(bool IsActive);

/// <summary>
/// Super Admin: switch one service at one place. CountryId only = whole country, + StateId = that
/// state, + CityId = that city. IsEnabled null removes the rule, so the place follows its parent again.
/// </summary>
public record ServiceRuleRequest(int CategoryId, int CountryId, int? StateId, int? CityId, bool? IsEnabled);

public record CategoryRequest([Required] string Name, string? Icon, string? Description, bool IsActive = true, bool AsksGuestCount = false,
    [Range(1, 99)] int? MinimumAge = null);

public record CouponRequest(
    [Required] string Code,
    string? Description,
    [Range(0, 100)] decimal DiscountPercent,
    decimal MaxDiscount,
    string ValidFrom,
    string ValidTo,
    int UsageLimit,
    bool IsActive = true);

/// <summary>
/// Super Admin plan editor. IsFree = offered free in every country. Otherwise MonthlyPrice is the price
/// in Indian Rupees; other countries see it converted with their exchange rate. Prices = optional custom
/// prices for single countries, in their own currency (replace the converted price there).
/// MaxFacilities / CommissionPercent apply to provider plans, the booking perks to user plans.
/// </summary>
public record PlanRequest(
    [Required] string Name,
    PlanAudience Audience,
    bool IsFree,
    [Range(0, 100_000_000)] decimal MonthlyPrice,
    List<PlanPriceItem>? Prices,
    int MaxFacilities,
    [Range(0, 100)] decimal CommissionPercent,
    [Range(0, 100)] decimal BookingDiscountPercent,
    [Range(0, 365)] int BookAheadDays,
    bool FreeLateCancellation,
    string? Features,
    bool IsActive = true,
    [Range(0, 3650)] int ActiveDays = 0);

public record PlanPriceItem(int CountryId, [Range(0, 10_000_000)] decimal? MonthlyPrice);

// ---------------- Venue payment settings ----------------
/// <summary>
/// AdvancePercent: share customers pay online (Razorpay) when booking, the rest at the venue.
/// Refund policy (customer cancellations): full refund FullRefundHours+ before the start, PartialRefundPercent
/// PartialRefundHours+ before, nothing after. Null keeps the current value (older app versions don't send it).
/// Bank / UPI details: where X-Zone pays the venue its share.
/// </summary>
public record PayoutRequest(
    bool AcceptsDirectPayment,
    [Range(10, 100)] decimal AdvancePercent,
    [MaxLength(100)] string? UpiId,
    [MaxLength(100)] string? AccountHolderName,
    [MaxLength(100)] string? BankName,
    [MaxLength(40)] string? AccountNumber,
    [MaxLength(30)] string? IfscCode,
    [MaxLength(100)] string? BranchName,
    [MaxLength(500)] string? PaymentInstructions,
    [Range(0, 720)] int? FullRefundHours = null,
    [Range(0, 720)] int? PartialRefundHours = null,
    [Range(0, 100)] decimal? PartialRefundPercent = null);

public record SettlementRequest(
    int ProviderId,
    [Range(0.01, 100_000_000)] decimal Amount,
    [Required, MaxLength(100)] string Reference,
    [MaxLength(500)] string? Note,
    DateTime? PaidAt);

public record VerifyAdvanceRequest(bool Approve, string? Reason);

// ---------------- Web Push ----------------
/// <summary>The JSON a browser's PushSubscription.toJSON() produces.</summary>
public record PushKeys([Required] string P256dh, [Required] string Auth);
public record PushSubscribeRequest([Required, MaxLength(1000)] string Endpoint, [Required] PushKeys Keys);
public record PushUnsubscribeRequest([Required] string Endpoint);

// ---------------- Firebase Cloud Messaging ----------------
/// <summary>Platform: "android", "ios" or "web".</summary>
public record FcmRegisterRequest(
    [Required, MinLength(20), MaxLength(500)] string Token,
    [Required, RegularExpression("^(?i)(android|ios|web)$", ErrorMessage = "Platform must be android, ios or web.")] string Platform);
public record FcmUnregisterRequest([Required, MaxLength(500)] string Token);
