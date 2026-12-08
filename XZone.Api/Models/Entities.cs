namespace XZone.Api.Models;

// ---------------------------------------------------------------
// Location hierarchy: Country -> State/Province -> City -> Area
// ---------------------------------------------------------------
public class Country
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Code { get; set; } = "";            // ISO code e.g. IN, US
    public string CurrencyCode { get; set; } = "";    // INR, USD
    public string CurrencySymbol { get; set; } = "";  // ₹, $
    public string Timezone { get; set; } = "UTC";     // IANA e.g. Asia/Kolkata
    public bool IsActive { get; set; } = true;
    /// <summary>
    /// Exchange rate fixed by the Super Admin: rupees for one unit of this country's currency
    /// (USA 85 = "1 USD = ₹85"). Null = use the live rate below. Rupee countries are always 1.
    /// </summary>
    public decimal? InrPerUnit { get; set; }
    /// <summary>Live rate (rupees per unit), refreshed automatically from a public exchange-rate service.</summary>
    public decimal? AutoInrPerUnit { get; set; }
    public DateTime? AutoRateUpdatedAt { get; set; }
    public List<State> States { get; set; } = new();
}

public class State
{
    public int Id { get; set; }
    public int CountryId { get; set; }
    public Country? Country { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Off = everything in this state is hidden from customers and closed to new providers.</summary>
    public bool IsActive { get; set; } = true;
    public List<City> Cities { get; set; } = new();
}

public class City
{
    public int Id { get; set; }
    public int StateId { get; set; }
    public State? State { get; set; }
    public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public List<Area> Areas { get; set; } = new();
}

public class Area
{
    public int Id { get; set; }
    public int CityId { get; set; }
    public City? City { get; set; }
    public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;
}

/// <summary>
/// Super Admin switch for one service (category) in one place: a whole country (StateId and CityId
/// null), a state (CityId null) or a city. The most specific rule wins; no rule means the service is on.
/// </summary>
public class CategoryLocationRule
{
    public int Id { get; set; }
    public int CategoryId { get; set; }
    public int CountryId { get; set; }
    public int? StateId { get; set; }
    public int? CityId { get; set; }
    public bool IsEnabled { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

// ---------------------------------------------------------------
// Accounts
// ---------------------------------------------------------------
public class User
{
    public int Id { get; set; }
    public string FullName { get; set; } = "";
    public string Email { get; set; } = "";
    public string Mobile { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public UserRole Role { get; set; } = UserRole.User;
    public bool IsBlocked { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>Asked the first time the user books an age-restricted venue. Only an admin can clear it afterwards.</summary>
    public DateOnly? DateOfBirth { get; set; }
    /// <summary>Profile picture, an /uploads/avatars/... URL (null = show initials).</summary>
    public string? ProfileImageUrl { get; set; }
    /// <summary>Goes up on password change/reset and on block, so every token issued before stops working.</summary>
    public int TokenVersion { get; set; }
    /// <summary>Set when the account still uses a published demo password; the API allows nothing else until it is changed.</summary>
    public bool MustChangePassword { get; set; }
    /// <summary>Wrong passwords in a row; 5 locks sign-in until LockoutUntil.</summary>
    public int FailedLoginCount { get; set; }
    public DateTime? LockoutUntil { get; set; }
    /// <summary>Customers: decides which membership plans and which currency they see.</summary>
    public int? CountryId { get; set; }
    /// <summary>Customers: membership plan (a User plan) and when it ends; a request waits for the admin.</summary>
    public int? SubscriptionPlanId { get; set; }
    public DateTime? SubscriptionValidTo { get; set; }
    public int? RequestedPlanId { get; set; }
    public DateTime? PlanRequestedAt { get; set; }
    /// <summary>The free membership trial was given (it can be used once).</summary>
    public bool TrialUsed { get; set; }
    /// <summary>Forgot password: hash of the emailed 6-digit code, usable until ResetCodeExpiresAt.</summary>
    public string? ResetCodeHash { get; set; }
    public DateTime? ResetCodeExpiresAt { get; set; }
    public int ResetCodeAttempts { get; set; }
    public Provider? Provider { get; set; }
}

public class Category
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Icon { get; set; } = "🏟️";
    public string Description { get; set; } = "";
    public bool IsActive { get; set; } = true;
    /// <summary>Bookings in this category ask how many guests are coming (pubs, party spaces).</summary>
    public bool AsksGuestCount { get; set; }
    /// <summary>Age-restricted category: the customer must be at least this old on the booking date (null = no limit).</summary>
    public int? MinimumAge { get; set; }
}

public class SubscriptionPlan
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Provider plans (commission, facility limit) or User / customer memberships (booking perks).</summary>
    public PlanAudience Audience { get; set; } = PlanAudience.Provider;
    /// <summary>
    /// Monthly price in Indian Rupees (0 = free plan, offered everywhere). Other countries see it
    /// converted with their exchange rate, unless Prices holds a custom price for that country.
    /// </summary>
    public decimal MonthlyPrice { get; set; }
    /// <summary>"INR" once the price is in rupees. Plans from before rupee pricing keep their old code
    /// until the Super Admin enters the India price, and meanwhile only use custom country prices.</summary>
    public string CurrencyCode { get; set; } = "INR";
    public int MaxFacilities { get; set; }            // provider plans: 0 = unlimited
    public decimal CommissionPercent { get; set; }    // provider plans
    /// <summary>User plans: % off every booking (after any coupon).</summary>
    public decimal BookingDiscountPercent { get; set; }
    /// <summary>User plans: how many days ahead members can book (0 = the standard 14).</summary>
    public int BookAheadDays { get; set; }
    /// <summary>User plans: shown as a benefit; applies once a cancellation policy exists.</summary>
    public bool FreeLateCancellation { get; set; }
    /// <summary>
    /// How many days the plan stays active once given (0 = no end). Free plans: the free trial, started
    /// automatically at sign-up and usable once. Paid plans: each activation / renewal adds this many days.
    /// </summary>
    public int ActiveDays { get; set; }
    public string Features { get; set; } = "";        // comma separated
    public bool IsActive { get; set; } = true;
    public List<PlanPrice> Prices { get; set; } = new();
}

/// <summary>Optional custom monthly price of a paid plan in one country, in that country's currency
/// (replaces the converted rupee price there).</summary>
public class PlanPrice
{
    public int Id { get; set; }
    public int SubscriptionPlanId { get; set; }
    public SubscriptionPlan? SubscriptionPlan { get; set; }
    public int CountryId { get; set; }
    public decimal MonthlyPrice { get; set; }
}

public class Provider
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }

    public string BusinessName { get; set; } = "";
    public string OwnerName { get; set; } = "";
    public string Mobile { get; set; } = "";
    public string Email { get; set; } = "";
    public string Description { get; set; } = "";

    public int CategoryId { get; set; }               // Business type
    public Category? Category { get; set; }

    public int CountryId { get; set; }
    public Country? Country { get; set; }
    public int StateId { get; set; }
    public State? State { get; set; }
    public int CityId { get; set; }
    public City? City { get; set; }
    public int? AreaId { get; set; }
    public Area? Area { get; set; }
    public string Address { get; set; } = "";
    public double Latitude { get; set; }
    public double Longitude { get; set; }

    public string CurrencyCode { get; set; } = "INR";

    public ProviderStatus Status { get; set; } = ProviderStatus.Pending;
    public string? RejectionReason { get; set; }
    public bool IsFeatured { get; set; }
    public decimal? CommissionPercent { get; set; }   // overrides plan/default when set

    public int? SubscriptionPlanId { get; set; }
    public SubscriptionPlan? SubscriptionPlan { get; set; }
    public DateTime? SubscriptionValidTo { get; set; }
    /// <summary>Paid plan the provider asked for; the admin approves it and sets the expiry.</summary>
    public int? RequestedPlanId { get; set; }
    public DateTime? PlanRequestedAt { get; set; }
    /// <summary>The free trial was given (it can be used once). On the free plan with no end date = trial over.</summary>
    public bool TrialUsed { get; set; }

    // ---- Payments: customers pay AdvancePercent online with Razorpay (to X-Zone), the balance at the venue.
    // The bank / UPI details below are where X-Zone pays the venue its share (see ProviderSettlement).
    public bool AcceptsDirectPayment { get; set; }        // older direct-UPI bookings only; new bookings are Razorpay
    public decimal AdvancePercent { get; set; } = 30;     // % of booking amount paid online in advance (100 = full)

    // ---- Cancellation policy for customer cancellations (a venue cancellation always refunds in full)
    /// <summary>Cancelled at least this many hours before the start: full refund.</summary>
    public int FullRefundHours { get; set; } = 24;
    /// <summary>Cancelled at least this many hours before the start (but less than FullRefundHours): PartialRefundPercent back.</summary>
    public int PartialRefundHours { get; set; } = 6;
    public decimal PartialRefundPercent { get; set; } = 50;
    public string? UpiId { get; set; }                    // e.g. abcsports@okhdfcbank
    public string? UpiQrUrl { get; set; }                 // uploaded QR image
    public string? AccountHolderName { get; set; }
    public string? BankName { get; set; }
    public string? AccountNumber { get; set; }
    public string? IfscCode { get; set; }                 // IFSC / SWIFT / routing code
    public string? BranchName { get; set; }
    public string? PaymentInstructions { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ApprovedAt { get; set; }

    public List<Facility> Facilities { get; set; } = new();
    public List<ProviderMedia> Media { get; set; } = new();
    public List<ProviderDocument> Documents { get; set; } = new();
    public List<Review> Reviews { get; set; } = new();
}

public class ProviderDocument
{
    public int Id { get; set; }
    public int ProviderId { get; set; }
    public Provider? Provider { get; set; }
    public string DocumentType { get; set; } = "";    // e.g. Business License, ID Proof
    public string FileName { get; set; } = "";
    public string FileUrl { get; set; } = "";
    public bool IsVerified { get; set; }
    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;
}

public class ProviderMedia
{
    public int Id { get; set; }
    public int ProviderId { get; set; }
    public Provider? Provider { get; set; }
    public int? FacilityId { get; set; }              // null = business-level photo
    public Facility? Facility { get; set; }
    public MediaType MediaType { get; set; }
    public string Url { get; set; } = "";
    public string Caption { get; set; } = "";
    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;
}

// ---------------------------------------------------------------
// Generic bookable resource (court, table, ground, room, desk ...)
// ---------------------------------------------------------------
public class Facility
{
    public int Id { get; set; }
    public int ProviderId { get; set; }
    public Provider? Provider { get; set; }
    public int CategoryId { get; set; }
    public Category? Category { get; set; }

    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public int Capacity { get; set; } = 1;
    public decimal PricePerSlot { get; set; }         // price for one slot in provider currency
    public int SlotDurationMinutes { get; set; } = 60;
    public string Features { get; set; } = "";        // comma separated, e.g. "AC,Floodlights"
    public FacilityStatus Status { get; set; } = FacilityStatus.Active;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public List<FacilityAvailability> Availability { get; set; } = new();
    public List<ProviderMedia> Media { get; set; } = new();
}

public class FacilityAvailability
{
    public int Id { get; set; }
    public int FacilityId { get; set; }
    public Facility? Facility { get; set; }
    public DayOfWeek DayOfWeek { get; set; }
    public TimeOnly OpenTime { get; set; }
    public TimeOnly CloseTime { get; set; }
    public bool IsClosed { get; set; }
}

public class FacilityClosure
{
    public int Id { get; set; }
    public int ProviderId { get; set; }
    public Provider? Provider { get; set; }
    public int? FacilityId { get; set; }              // null = whole business closed
    public Facility? Facility { get; set; }
    public DateOnly Date { get; set; }
    public string Reason { get; set; } = "";
}

// ---------------------------------------------------------------
// Booking, payments, reviews ...
// ---------------------------------------------------------------
public class Booking
{
    public int Id { get; set; }
    public string BookingNumber { get; set; } = "";
    public int UserId { get; set; }
    public User? User { get; set; }
    public int ProviderId { get; set; }
    public Provider? Provider { get; set; }
    public int FacilityId { get; set; }
    public Facility? Facility { get; set; }

    public DateOnly BookingDate { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }

    public decimal Amount { get; set; }               // before discount
    public decimal DiscountAmount { get; set; }
    public decimal FinalAmount { get; set; }          // what user pays
    public decimal CommissionPercent { get; set; }
    public decimal CommissionAmount { get; set; }     // platform share
    public decimal ProviderEarning { get; set; }      // provider share
    public string CurrencyCode { get; set; } = "INR";
    public string? CouponCode { get; set; }

    // Direct (UPI / bank) advance payment
    public decimal AdvanceAmount { get; set; }        // amount to pay in advance (0 when not DirectUpi)
    public decimal PaidAmount { get; set; }           // total received so far
    public string? PaymentReference { get; set; }     // UTR / transaction id entered by the customer
    public string? PaymentProofUrl { get; set; }      // screenshot uploaded by the customer
    public DateTime? PaymentSubmittedAt { get; set; }
    public string? PaymentRejectReason { get; set; }

    public PaymentMethod PaymentMethod { get; set; }
    public PaymentStatus PaymentStatus { get; set; } = PaymentStatus.Pending;
    public BookingStatus BookingStatus { get; set; } = BookingStatus.Pending;
    public int? Guests { get; set; }                  // only for categories with AsksGuestCount
    public string? Notes { get; set; }
    public string? CancelReason { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CancelledAt { get; set; }
    public List<Review> Reviews { get; set; } = new();
    public List<Payment> Payments { get; set; } = new();
    public List<Refund> Refunds { get; set; } = new();
    /// <summary>Customer's payment screenshot (new uploads). Older bookings may still use PaymentProofUrl.</summary>
    public PaymentProof? PaymentProof { get; set; }
}

/// <summary>
/// Screenshot / PDF of a direct UPI or bank payment. Stored in the database (not on the server's disk)
/// so the venue can always open it, whichever server the customer uploaded it to and after redeploys.
/// </summary>
public class PaymentProof
{
    public int Id { get; set; }
    public int BookingId { get; set; }
    public Booking? Booking { get; set; }
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public byte[] Data { get; set; } = Array.Empty<byte>();
    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;
}

public class Payment
{
    public int Id { get; set; }
    public int BookingId { get; set; }
    public Booking? Booking { get; set; }
    public decimal Amount { get; set; }
    public string CurrencyCode { get; set; } = "";
    public PaymentMethod Method { get; set; }
    public PaymentStatus Status { get; set; }
    /// <summary>Razorpay payment id (pay_...) for online payments, refund id (rfnd_...) for refund rows.</summary>
    public string TransactionRef { get; set; } = "";
    /// <summary>Razorpay order id (order_...). Unique: one order is recorded once (browser and webhook may both report it).</summary>
    public string? GatewayOrderId { get; set; }
    /// <summary>
    /// What Razorpay actually charged when it was another currency than the booking's (e.g. rupees for a USD booking
    /// when International Payments are off). Amount / CurrencyCode stay in the booking's currency.
    /// </summary>
    public decimal? GatewayAmount { get; set; }
    public string? GatewayCurrency { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Money given back for a cancelled booking. Online payments are refunded through Razorpay; older direct UPI
/// payments are refunded by the venue itself (Status Manual until the venue marks it done).
/// Shown to the customer, the venue and the Super Admin.
/// </summary>
public class Refund
{
    public int Id { get; set; }
    public int BookingId { get; set; }
    public Booking? Booking { get; set; }
    /// <summary>The online payment refunded (null for manual refunds).</summary>
    public int? PaymentId { get; set; }
    public Payment? Payment { get; set; }
    public decimal Amount { get; set; }
    public string CurrencyCode { get; set; } = "";
    /// <summary>Share of the online payment given back (100 = full, from the venue's cancellation policy).</summary>
    public decimal Percent { get; set; }
    public RefundStatus Status { get; set; }
    public RefundInitiator InitiatedBy { get; set; }
    public int? InitiatedByUserId { get; set; }
    public string Reason { get; set; } = "";
    /// <summary>Razorpay refund id (rfnd_...).</summary>
    public string? GatewayRefundId { get; set; }
    public string? FailureReason { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ProcessedAt { get; set; }
}

/// <summary>A payout from X-Zone to a venue of its share of the online (Razorpay) booking money.</summary>
public class ProviderSettlement
{
    public int Id { get; set; }
    public int ProviderId { get; set; }
    public Provider? Provider { get; set; }
    public decimal Amount { get; set; }
    public string CurrencyCode { get; set; } = "";
    /// <summary>Bank UTR / UPI reference of the transfer to the venue.</summary>
    public string Reference { get; set; } = "";
    public string? Note { get; set; }
    public DateTime PaidAt { get; set; } = DateTime.UtcNow;
    public int? CreatedByUserId { get; set; }
}

public class Review
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
    public int ProviderId { get; set; }
    public Provider? Provider { get; set; }
    public int? BookingId { get; set; }
    public Booking? Booking { get; set; }
    public int Rating { get; set; }                   // 1..5
    public string Comment { get; set; } = "";
    public string? ProviderReply { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class Notification
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
    public string Title { get; set; } = "";
    public string Message { get; set; } = "";
    public string? Link { get; set; }
    public bool IsRead { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>A browser/device that asked for Web Push alerts for this user.</summary>
public class PushSubscription
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
    public string Endpoint { get; set; } = "";
    public string P256dh { get; set; } = "";
    public string Auth { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>A Firebase Cloud Messaging registration token: the Android / iOS app, or the website using Firebase.</summary>
public class FcmToken
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
    public string Token { get; set; } = "";
    /// <summary>"android", "ios" or "web".</summary>
    public string Platform { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class Complaint
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
    public int? ProviderId { get; set; }
    public Provider? Provider { get; set; }
    public int? BookingId { get; set; }
    public Booking? Booking { get; set; }
    public string Subject { get; set; } = "";
    public string Description { get; set; } = "";
    public ComplaintStatus Status { get; set; } = ComplaintStatus.Open;
    public string? AdminResponse { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class Coupon
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public decimal DiscountPercent { get; set; }
    public decimal MaxDiscount { get; set; }          // 0 = no cap
    public DateOnly ValidFrom { get; set; }
    public DateOnly ValidTo { get; set; }
    public int UsageLimit { get; set; }               // 0 = unlimited
    public int UsedCount { get; set; }
    public bool IsActive { get; set; } = true;
}

public class PlatformSetting
{
    public int Id { get; set; }
    public decimal DefaultCommissionPercent { get; set; } = 10;
    public int PendingPaymentHoldMinutes { get; set; } = 20;

    // ---- Where providers and users pay for plans (set by the Super Admin)
    /// <summary>Name shown in the UPI app when paying.</summary>
    public string? PayeeName { get; set; }
    /// <summary>UPI ID for the generated QR code (India / rupee payments only).</summary>
    public string? UpiId { get; set; }
    public string? BankName { get; set; }
    public string? AccountHolderName { get; set; }
    public string? AccountNumber { get; set; }
    public string? IfscCode { get; set; }
    public string? BranchName { get; set; }
    /// <summary>For transfers from outside India.</summary>
    public string? SwiftCode { get; set; }
    /// <summary>Extra instructions shown on the payment screen.</summary>
    public string? PaymentInstructions { get; set; }

    // ---- Razorpay for plan payments (set by the Super Admin; used instead of the settings file when set)
    public string? RazorpayKeyId { get; set; }
    public string? RazorpayKeySecret { get; set; }
    public string? RazorpayWebhookSecret { get; set; }

    // ---- Email (SMTP) set by the Super Admin (Admin > Integrations); used instead of the settings file when SmtpHost is set
    public string? SmtpHost { get; set; }
    public int? SmtpPort { get; set; }
    public bool? SmtpEnableSsl { get; set; }
    public string? SmtpUser { get; set; }
    public string? SmtpPassword { get; set; }
    public string? SmtpFrom { get; set; }

    // ---- Twilio SMS / WhatsApp set by the Super Admin (Admin > Integrations)
    public string? TwilioAccountSid { get; set; }
    public string? TwilioAuthToken { get; set; }
    /// <summary>Twilio phone number that sends SMS, e.g. +14155550100.</summary>
    public string? TwilioSmsFrom { get; set; }
    /// <summary>Twilio WhatsApp sender number, e.g. +14155238886 (without "whatsapp:").</summary>
    public string? TwilioWhatsAppFrom { get; set; }
    /// <summary>"sms" or "whatsapp": how messages go out (WhatsApp falls back to SMS when it fails).</summary>
    public string? TwilioChannel { get; set; }
    /// <summary>Added to mobile numbers saved without a country code, e.g. +91.</summary>
    public string? TwilioDefaultDialCode { get; set; }
    public bool TwilioBookingToCustomer { get; set; }
    public bool TwilioBookingToVenue { get; set; }
    public bool TwilioPasswordReset { get; set; }
    /// <summary>WhatsApp Content SIDs (HX...) of Meta-approved templates, JSON {"customer":"HX..","venue":"HX..","reset":"HX.."}; each has one variable {{1}} = the message.</summary>
    public string? TwilioTemplates { get; set; }

    // ---- Zia voice assistant, set by the Super Admin (Admin > Integrations). The Zia server reads them from /api/zia/config.
    /// <summary>Google Gemini API key: Zia's voice and typed chat.</summary>
    public string? ZiaGeminiKey { get; set; }
    /// <summary>Anthropic API key: tasks Zia does in the app. Without it Zia only answers questions.</summary>
    public string? ZiaAnthropicKey { get; set; }
    /// <summary>Off = the Zia button disappears from the site and calls are refused.</summary>
    public bool ZiaEnabled { get; set; } = true;
}

public enum PlanPaymentStatus { Submitted = 0, Approved = 1, Rejected = 2 }

/// <summary>
/// A provider's or user's payment for a paid plan, made by UPI / bank transfer to the platform and
/// proved with a reference and receipt. The Super Admin team checks it and activates the plan.
/// </summary>
public class PlanPayment
{
    public int Id { get; set; }
    /// <summary>The paying account (the provider's login or the customer).</summary>
    public int UserId { get; set; }
    public int? ProviderId { get; set; }
    public PlanAudience Audience { get; set; }
    public int SubscriptionPlanId { get; set; }
    public string PlanName { get; set; } = "";
    /// <summary>What they were asked to pay, in their own currency (worked out by the server).</summary>
    public decimal Amount { get; set; }
    public string CurrencyCode { get; set; } = "INR";
    /// <summary>UPI UTR / bank transaction ID typed by the payer.</summary>
    public string Reference { get; set; } = "";
    public string? ProofFileName { get; set; }
    public string? ProofContentType { get; set; }
    public byte[]? ProofData { get; set; }
    public PlanPaymentStatus Status { get; set; } = PlanPaymentStatus.Submitted;
    public string? RejectReason { get; set; }
    public DateTime SubmittedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ReviewedAt { get; set; }
    public int? ReviewedByUserId { get; set; }
    /// <summary>"Razorpay" for online payments (activated automatically); null for UPI / bank transfer with a receipt.</summary>
    public string? Gateway { get; set; }
    /// <summary>Razorpay order_id (unique: an order activates a plan only once). Reference holds the payment_id.</summary>
    public string? GatewayOrderId { get; set; }
}
