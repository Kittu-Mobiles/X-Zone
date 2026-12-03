namespace XZone.Api.Models;

public enum UserRole { User = 1, Provider = 2, Admin = 3 }

public enum ProviderStatus { Pending = 0, Approved = 1, Rejected = 2, Blocked = 3 }

public enum FacilityStatus { Active = 0, Inactive = 1, Maintenance = 2 }

public enum BookingStatus { Pending = 0, Confirmed = 1, Completed = 2, Cancelled = 3 }

/// <summary>
/// Verifying   = customer paid the advance directly (UPI / bank) and submitted the reference; venue must verify.
/// AdvancePaid = venue confirmed the advance; balance is collected at the venue.
/// </summary>
public enum PaymentStatus { Pending = 0, Paid = 1, Refunded = 2, Failed = 3, Verifying = 4, AdvancePaid = 5 }

/// <summary>
/// Online    = Razorpay (the only way new bookings are paid: the advance online, the balance at the venue)
/// Cash      = pay everything at the venue (older bookings only)
/// DirectUpi = advance straight to the venue's UPI ID / bank account (older bookings only)
/// </summary>
public enum PaymentMethod { Online = 0, Cash = 1, DirectUpi = 2 }

/// <summary>
/// Pending   = Razorpay accepted the refund; the money reaches the customer in 5-7 working days
/// Processed = Razorpay paid the money back
/// Failed    = Razorpay refused it (the Super Admin can try again)
/// Manual    = older direct UPI / bank payment: the venue pays it back itself
/// Completed = a manual refund the venue marked as paid back
/// </summary>
public enum RefundStatus { Pending = 0, Processed = 1, Failed = 2, Manual = 3, Completed = 4 }

/// <summary>Who cancelled the booking that was refunded.</summary>
public enum RefundInitiator { Customer = 0, Provider = 1, Admin = 2, System = 3 }

public enum MediaType { Image = 0, Video = 1 }

/// <summary>Who a subscription plan is for.</summary>
public enum PlanAudience { Provider = 0, User = 1 }

public enum ComplaintStatus { Open = 0, InProgress = 1, Resolved = 2, Closed = 3 }
