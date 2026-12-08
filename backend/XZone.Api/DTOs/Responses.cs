using System.Linq.Expressions;
using XZone.Api.Models;

namespace XZone.Api.DTOs;

public class BookingDto
{
    public int Id { get; set; }
    public string BookingNumber { get; set; } = "";
    public DateOnly BookingDate { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
    public decimal Amount { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal FinalAmount { get; set; }
    public decimal CommissionPercent { get; set; }
    public decimal CommissionAmount { get; set; }
    public decimal ProviderEarning { get; set; }
    public string CurrencyCode { get; set; } = "";
    public string? CouponCode { get; set; }
    public decimal AdvanceAmount { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal BalanceAmount => FinalAmount - PaidAmount;
    public string? PaymentReference { get; set; }
    public string? PaymentProofUrl { get; set; }
    /// <summary>A payment screenshot exists; open it with GET /api/bookings/{id}/payment-proof.</summary>
    public bool HasPaymentProof { get; set; }
    public DateTime? PaymentSubmittedAt { get; set; }
    public string? PaymentRejectReason { get; set; }
    public PaymentMethod PaymentMethod { get; set; }
    public PaymentStatus PaymentStatus { get; set; }
    public BookingStatus BookingStatus { get; set; }
    public int? Guests { get; set; }
    public string? Notes { get; set; }
    public string? CancelReason { get; set; }
    public DateTime CreatedAt { get; set; }

    public int UserId { get; set; }
    public string UserName { get; set; } = "";
    public string UserEmail { get; set; } = "";
    public string UserMobile { get; set; } = "";

    public int ProviderId { get; set; }
    public string ProviderName { get; set; } = "";
    public string ProviderAddress { get; set; } = "";
    public string ProviderMobile { get; set; } = "";
    public string City { get; set; } = "";
    public string Country { get; set; } = "";

    public int FacilityId { get; set; }
    public string FacilityName { get; set; } = "";
    public string CategoryName { get; set; } = "";
    public string CategoryIcon { get; set; } = "";
    public int? MinimumAge { get; set; }

    public bool HasReview { get; set; }
    /// <summary>Refunded (or being refunded) so far; failed refunds not counted.</summary>
    public decimal RefundedAmount { get; set; }
    public RefundStatus? RefundStatus { get; set; }
    public string? TransactionRef { get; set; }

    public static readonly Expression<Func<Booking, BookingDto>> Projection = b => new BookingDto
    {
        Id = b.Id,
        BookingNumber = b.BookingNumber,
        BookingDate = b.BookingDate,
        StartTime = b.StartTime,
        EndTime = b.EndTime,
        Amount = b.Amount,
        DiscountAmount = b.DiscountAmount,
        FinalAmount = b.FinalAmount,
        CommissionPercent = b.CommissionPercent,
        CommissionAmount = b.CommissionAmount,
        ProviderEarning = b.ProviderEarning,
        CurrencyCode = b.CurrencyCode,
        CouponCode = b.CouponCode,
        AdvanceAmount = b.AdvanceAmount,
        PaidAmount = b.PaidAmount,
        PaymentReference = b.PaymentReference,
        PaymentProofUrl = b.PaymentProofUrl,
        HasPaymentProof = b.PaymentProof != null || b.PaymentProofUrl != null,
        PaymentSubmittedAt = b.PaymentSubmittedAt,
        PaymentRejectReason = b.PaymentRejectReason,
        PaymentMethod = b.PaymentMethod,
        PaymentStatus = b.PaymentStatus,
        BookingStatus = b.BookingStatus,
        Guests = b.Guests,
        Notes = b.Notes,
        CancelReason = b.CancelReason,
        CreatedAt = b.CreatedAt,
        UserId = b.UserId,
        UserName = b.User!.FullName,
        UserEmail = b.User.Email,
        UserMobile = b.User.Mobile,
        ProviderId = b.ProviderId,
        ProviderName = b.Provider!.BusinessName,
        ProviderAddress = b.Provider.Address,
        ProviderMobile = b.Provider.Mobile,
        City = b.Provider.City!.Name,
        Country = b.Provider.Country!.Name,
        FacilityId = b.FacilityId,
        FacilityName = b.Facility!.Name,
        CategoryName = b.Facility.Category!.Name,
        CategoryIcon = b.Facility.Category.Icon,
        MinimumAge = b.Facility.Category.MinimumAge,
        HasReview = b.Reviews.Any(),
        TransactionRef = b.Payments.Where(p => p.Status == PaymentStatus.Paid).Select(p => p.TransactionRef).FirstOrDefault(),
        RefundedAmount = b.Refunds.Where(r => r.Status != Models.RefundStatus.Failed).Sum(r => (decimal?)r.Amount) ?? 0,
        RefundStatus = b.Refunds.OrderByDescending(r => r.Id).Select(r => (Models.RefundStatus?)r.Status).FirstOrDefault(),
    };
}

/// <summary>One refund, as the customer, the venue and the Super Admin see it.</summary>
public class RefundDto
{
    public int Id { get; set; }
    public int BookingId { get; set; }
    public string BookingNumber { get; set; } = "";
    public DateOnly BookingDate { get; set; }
    public TimeOnly StartTime { get; set; }
    public string FacilityName { get; set; } = "";
    public int ProviderId { get; set; }
    public string ProviderName { get; set; } = "";
    public int UserId { get; set; }
    public string UserName { get; set; } = "";
    public decimal BookingAmount { get; set; }
    public decimal Amount { get; set; }
    public string CurrencyCode { get; set; } = "";
    public decimal Percent { get; set; }
    public RefundStatus Status { get; set; }
    public RefundInitiator InitiatedBy { get; set; }
    public string Reason { get; set; } = "";
    /// <summary>Razorpay refund id (rfnd_...); null for a refund the venue pays back itself.</summary>
    public string? GatewayRefundId { get; set; }
    /// <summary>The Razorpay payment refunded (pay_...).</summary>
    public string? PaymentRef { get; set; }
    public string? FailureReason { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ProcessedAt { get; set; }

    public static readonly Expression<Func<Refund, RefundDto>> Projection = r => new RefundDto
    {
        Id = r.Id,
        BookingId = r.BookingId,
        BookingNumber = r.Booking!.BookingNumber,
        BookingDate = r.Booking.BookingDate,
        StartTime = r.Booking.StartTime,
        FacilityName = r.Booking.Facility!.Name,
        ProviderId = r.Booking.ProviderId,
        ProviderName = r.Booking.Provider!.BusinessName,
        UserId = r.Booking.UserId,
        UserName = r.Booking.User!.FullName,
        BookingAmount = r.Booking.FinalAmount,
        Amount = r.Amount,
        CurrencyCode = r.CurrencyCode,
        Percent = r.Percent,
        Status = r.Status,
        InitiatedBy = r.InitiatedBy,
        Reason = r.Reason,
        GatewayRefundId = r.GatewayRefundId,
        PaymentRef = r.Payment != null ? r.Payment.TransactionRef : null,
        FailureReason = r.FailureReason,
        CreatedAt = r.CreatedAt,
        ProcessedAt = r.ProcessedAt,
    };
}
