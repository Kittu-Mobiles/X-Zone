using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using XZone.Api.Data;
using XZone.Api.DTOs;
using XZone.Api.Models;

namespace XZone.Api.Services;

public record SlotDto(string Start, string End, bool Available, string Status);

public record SlotsResult(
    int FacilityId,
    string Date,
    bool IsClosed,
    string? ClosedReason,
    string? OpenTime,
    string? CloseTime,
    int SlotDurationMinutes,
    decimal PricePerSlot,
    string CurrencyCode,
    List<SlotDto> Slots);

public record QuoteResult(
    int FacilityId,
    string FacilityName,
    string Date,
    string StartTime,
    string EndTime,
    int Slots,
    decimal Amount,
    decimal DiscountAmount,
    decimal FinalAmount,
    string CurrencyCode,
    string? CouponCode,
    string? CouponMessage,
    decimal MemberDiscount = 0,
    string? MemberPlan = null,
    // paid online with Razorpay now (the venue's advance %); the rest is paid at the venue
    decimal AdvanceAmount = 0,
    decimal AdvancePercent = 100,
    decimal BalanceAtVenue = 0);

/// <summary>
/// Core booking rules: slot generation, pricing, coupons and the
/// server-side double-booking check (StartA &lt; EndB AND EndA &gt; StartB).
/// </summary>
public class BookingService
{
    private static readonly SemaphoreSlim BookingLock = new(1, 1);

    /// <summary>Cancel reason of an unpaid online / UPI booking whose payment window ran out.</summary>
    public const string ExpiredReason = "Payment not completed in time";
    private readonly AppDbContext _db;
    private readonly NotificationService _notify;
    private readonly RazorpayService _rzp;
    private readonly SmsQueue _sms;

    public BookingService(AppDbContext db, NotificationService notify, RazorpayService rzp, SmsQueue sms)
    {
        _db = db;
        _notify = notify;
        _rzp = rzp;
        _sms = sms;
    }

    /// <summary>Share of the booking paid online up front (the venue's advance %, 10-100).</summary>
    public static decimal AdvanceFor(decimal finalAmount, decimal advancePercent) =>
        Math.Round(finalAmount * Math.Clamp(advancePercent, 10, 100) / 100m, 2);

    // ---------------------------------------------------------------- helpers
    public static bool TryParseDate(string? s, out DateOnly date) =>
        DateOnly.TryParseExact(s ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    public static bool TryParseTime(string? s, out TimeOnly time) =>
        TimeOnly.TryParseExact(s ?? "", new[] { "HH:mm", "HH:mm:ss", "H:mm" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    public static string Fmt(TimeOnly t) => t.ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Current local time for a country's IANA timezone (falls back to UTC). Works on servers without ICU too.</summary>
    public static DateTime NowIn(string? timezone) => TimeZones.NowIn(timezone);

    /// <summary>True when the booking still occupies its slot.</summary>
    public static bool IsBlocking(Booking b, int holdMinutes)
    {
        if (b.BookingStatus == BookingStatus.Cancelled) return false;
        if (b.BookingStatus == BookingStatus.Pending &&
            b.PaymentMethod != PaymentMethod.Cash &&
            b.PaymentStatus == PaymentStatus.Pending &&
            b.CreatedAt < DateTime.UtcNow.AddMinutes(-holdMinutes))
        {
            return false; // unpaid online / UPI booking whose hold expired
        }
        return true;
    }

    /// <summary>Completed years between a date of birth and the given day.</summary>
    public static int AgeOn(DateOnly dateOfBirth, DateOnly day)
    {
        var age = day.Year - dateOfBirth.Year;
        if (day < dateOfBirth.AddYears(age)) age--;
        return age;
    }

    public static bool Overlaps(TimeOnly startA, TimeOnly endA, TimeOnly startB, TimeOnly endB) =>
        startA < endB && endA > startB;

    public async Task<PlatformSetting> GetSettingsAsync()
    {
        var s = await _db.PlatformSettings.FirstOrDefaultAsync();
        if (s == null)
        {
            s = new PlatformSetting();
            _db.PlatformSettings.Add(s);
            await _db.SaveChangesAsync();
        }
        return s;
    }

    public async Task<decimal> GetCommissionPercentAsync(Provider p)
    {
        if (p.CommissionPercent.HasValue) return p.CommissionPercent.Value;
        if (p.SubscriptionPlanId.HasValue)
        {
            var plan = await GetEffectivePlanAsync(p);
            if (plan != null) return plan.CommissionPercent;
        }
        return (await GetSettingsAsync()).DefaultCommissionPercent;
    }

    /// <summary>The provider's plan, or the free plan once a paid plan's end date has passed.</summary>
    public async Task<SubscriptionPlan?> GetEffectivePlanAsync(Provider p)
    {
        if (!p.SubscriptionPlanId.HasValue) return null;
        var plan = await _db.SubscriptionPlans.FindAsync(p.SubscriptionPlanId.Value);
        if (plan == null || plan.MonthlyPrice == 0 || p.SubscriptionValidTo == null || p.SubscriptionValidTo > DateTime.UtcNow)
            return plan;
        return await PlanCatalog.FreePlanAsync(_db, PlanAudience.Provider) ?? plan;
    }

    /// <summary>A customer's membership perks while the plan is valid (null = no membership).</summary>
    public async Task<MemberPerks?> GetMemberPerksAsync(int userId)
    {
        var u = await _db.Users.AsNoTracking().Where(x => x.Id == userId)
            .Select(x => new { x.SubscriptionPlanId, x.SubscriptionValidTo }).FirstOrDefaultAsync();
        if (u?.SubscriptionPlanId == null || (u.SubscriptionValidTo != null && u.SubscriptionValidTo <= DateTime.UtcNow)) return null;
        var p = await _db.SubscriptionPlans.AsNoTracking().FirstOrDefaultAsync(x => x.Id == u.SubscriptionPlanId);
        if (p == null || p.Audience != PlanAudience.User) return null;
        return new MemberPerks(p.Id, p.Name, p.BookingDiscountPercent,
            p.BookAheadDays > 0 ? p.BookAheadDays : PlanCatalog.StandardBookAheadDays, p.FreeLateCancellation);
    }

    /// <summary>Membership discount on what is left after the coupon.</summary>
    private static decimal MemberDiscount(MemberPerks? perks, decimal amountAfterCoupon) =>
        perks == null || perks.DiscountPercent <= 0 ? 0 : Math.Round(amountAfterCoupon * Math.Min(perks.DiscountPercent, 100) / 100m, 2);

    /// <summary>Facility for slots / quote / booking; null when the Super Admin switched its location or service off.</summary>
    private async Task<Facility?> LoadFacilityAsync(int facilityId) =>
        await _db.Facilities
            .WhereLive(_db)
            .Include(f => f.Availability)
            .Include(f => f.Category)
            .Include(f => f.Provider!).ThenInclude(p => p.Country)
            .Include(f => f.Provider!).ThenInclude(p => p.User)
            .FirstOrDefaultAsync(f => f.Id == facilityId);

    private async Task<string?> ClosureReasonAsync(Facility f, DateOnly date)
    {
        var closure = await _db.FacilityClosures
            .Where(c => c.ProviderId == f.ProviderId && c.Date == date && (c.FacilityId == null || c.FacilityId == f.Id))
            .FirstOrDefaultAsync();
        return closure == null ? null : (string.IsNullOrWhiteSpace(closure.Reason) ? "Closed" : closure.Reason);
    }

    private async Task<List<Booking>> ActiveBookingsAsync(int facilityId, DateOnly date, int holdMinutes)
    {
        var list = await _db.Bookings
            .Where(b => b.FacilityId == facilityId && b.BookingDate == date && b.BookingStatus != BookingStatus.Cancelled)
            .ToListAsync();
        return list.Where(b => IsBlocking(b, holdMinutes)).ToList();
    }

    // ---------------------------------------------------------------- slots
    public async Task<SlotsResult?> GetSlotsAsync(int facilityId, DateOnly date)
    {
        var f = await LoadFacilityAsync(facilityId);
        if (f == null) return null;

        var settings = await GetSettingsAsync();
        var currency = f.Provider!.CurrencyCode;
        var dateStr = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        SlotsResult Closed(string reason) => new(f.Id, dateStr, true, reason, null, null,
            f.SlotDurationMinutes, f.PricePerSlot, currency, new List<SlotDto>());

        if (f.Status != FacilityStatus.Active) return Closed($"Facility is {f.Status}");
        if (f.Provider.Status != ProviderStatus.Approved) return Closed("Provider is not accepting bookings");

        var closure = await ClosureReasonAsync(f, date);
        if (closure != null) return Closed(closure);

        var day = f.Availability.FirstOrDefault(a => a.DayOfWeek == date.DayOfWeek);
        if (day == null || day.IsClosed || day.CloseTime <= day.OpenTime) return Closed("Closed on this day");

        var bookings = await ActiveBookingsAsync(f.Id, date, settings.PendingPaymentHoldMinutes);
        var now = NowIn(f.Provider.Country?.Timezone);
        var today = DateOnly.FromDateTime(now);
        var nowTime = TimeOnly.FromDateTime(now);

        var slots = new List<SlotDto>();
        var start = day.OpenTime;
        while (true)
        {
            var end = start.AddMinutes(f.SlotDurationMinutes);
            // stop when slot passes closing time or wraps past midnight
            if (end <= start || end > day.CloseTime) break;

            string status;
            if (date < today || (date == today && start <= nowTime)) status = "Past";
            else if (bookings.Any(b => Overlaps(start, end, b.StartTime, b.EndTime))) status = "Booked";
            else status = "Available";

            slots.Add(new SlotDto(Fmt(start), Fmt(end), status == "Available", status));
            start = end;
        }

        return new SlotsResult(f.Id, dateStr, false, null, Fmt(day.OpenTime), Fmt(day.CloseTime),
            f.SlotDurationMinutes, f.PricePerSlot, currency, slots);
    }

    // ---------------------------------------------------------------- quote / validate
    private record Validated(Facility Facility, DateOnly Date, TimeOnly Start, TimeOnly End, int SlotCount, decimal Amount);

    /// <param name="daysAhead">Booking window in days, today included (14 standard; longer for some memberships).</param>
    private async Task<(Validated? ok, string? error)> ValidateAsync(int facilityId, string dateStr, string startStr, string endStr,
        int daysAhead = PlanCatalog.StandardBookAheadDays)
    {
        if (!TryParseDate(dateStr, out var date)) return (null, "Invalid date. Use yyyy-MM-dd.");
        if (!TryParseTime(startStr, out var start) || !TryParseTime(endStr, out var end)) return (null, "Invalid time. Use HH:mm.");
        if (end <= start) return (null, "End time must be after start time.");

        var f = await LoadFacilityAsync(facilityId);
        if (f == null) return (null, "Facility not found.");
        if (f.Status != FacilityStatus.Active) return (null, "This facility is not available for booking.");
        if (f.Provider!.Status != ProviderStatus.Approved || f.Provider.User!.IsBlocked)
            return (null, "This provider is not accepting bookings.");

        var closure = await ClosureReasonAsync(f, date);
        if (closure != null) return (null, $"Closed on this date: {closure}");

        var day = f.Availability.FirstOrDefault(a => a.DayOfWeek == date.DayOfWeek);
        if (day == null || day.IsClosed) return (null, "The facility is closed on this day.");
        if (start < day.OpenTime || end > day.CloseTime)
            return (null, $"Booking must be within opening hours {Fmt(day.OpenTime)} - {Fmt(day.CloseTime)}.");

        var minutes = (int)(end - start).TotalMinutes;
        var offset = (int)(start - day.OpenTime).TotalMinutes;
        if (minutes % f.SlotDurationMinutes != 0 || offset % f.SlotDurationMinutes != 0)
            return (null, $"Bookings must align with {f.SlotDurationMinutes}-minute slots.");

        var now = NowIn(f.Provider.Country?.Timezone);
        var today = DateOnly.FromDateTime(now);
        if (date < today || (date == today && start <= TimeOnly.FromDateTime(now)))
            return (null, "You cannot book a time in the past.");
        if (date > today.AddDays(Math.Clamp(daysAhead, 1, 365) - 1))
            return (null, $"You can book up to {daysAhead} days ahead." +
                          (daysAhead <= PlanCatalog.StandardBookAheadDays ? " A membership can let you book further ahead." : ""));

        var slots = minutes / f.SlotDurationMinutes;
        return (new Validated(f, date, start, end, slots, f.PricePerSlot * slots), null);
    }

    private async Task<(Coupon? coupon, decimal discount, string? message)> ApplyCouponAsync(string? code, decimal amount)
    {
        if (string.IsNullOrWhiteSpace(code)) return (null, 0, null);
        var normalized = code.Trim().ToUpperInvariant();
        var c = await _db.Coupons.FirstOrDefaultAsync(x => x.Code == normalized);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (c == null || !c.IsActive) return (null, 0, "Invalid coupon code.");
        if (today < c.ValidFrom || today > c.ValidTo) return (null, 0, "This coupon has expired.");
        if (c.UsageLimit > 0 && c.UsedCount >= c.UsageLimit) return (null, 0, "This coupon has reached its usage limit.");

        var discount = Math.Round(amount * c.DiscountPercent / 100m, 2);
        if (c.MaxDiscount > 0 && discount > c.MaxDiscount) discount = c.MaxDiscount;
        return (c, discount, $"Coupon applied: {c.DiscountPercent:0.##}% off");
    }

    public async Task<(QuoteResult? quote, string? error)> QuoteAsync(QuoteRequest req, int userId = 0)
    {
        var perks = userId > 0 ? await GetMemberPerksAsync(userId) : null;
        var (v, error) = await ValidateAsync(req.FacilityId, req.Date, req.StartTime, req.EndTime,
            perks?.BookAheadDays ?? PlanCatalog.StandardBookAheadDays);
        if (v == null) return (null, error);

        var (coupon, couponDiscount, msg) = await ApplyCouponAsync(req.CouponCode, v.Amount);
        var member = MemberDiscount(perks, v.Amount - couponDiscount);
        var discount = couponDiscount + member;
        return (new QuoteResult(v.Facility.Id, v.Facility.Name, req.Date, Fmt(v.Start), Fmt(v.End), v.SlotCount,
            v.Amount, discount, v.Amount - discount, v.Facility.Provider!.CurrencyCode, coupon?.Code, msg,
            member, member > 0 ? perks!.PlanName : null,
            AdvanceFor(v.Amount - discount, v.Facility.Provider.AdvancePercent),
            Math.Clamp(v.Facility.Provider.AdvancePercent, 10, 100),
            v.Amount - discount - AdvanceFor(v.Amount - discount, v.Facility.Provider.AdvancePercent)), null);
    }

    // ---------------------------------------------------------------- create
    public async Task<(Booking? booking, string? error)> CreateAsync(int userId, CreateBookingRequest req)
    {
        await BookingLock.WaitAsync();
        try
        {
            await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

            var perks = await GetMemberPerksAsync(userId);
            var (v, error) = await ValidateAsync(req.FacilityId, req.Date, req.StartTime, req.EndTime,
                perks?.BookAheadDays ?? PlanCatalog.StandardBookAheadDays);
            if (v == null) return (null, error);

            var settings = await GetSettingsAsync();
            var existing = await ActiveBookingsAsync(v.Facility.Id, v.Date, settings.PendingPaymentHoldMinutes);
            if (existing.Any(b => Overlaps(v.Start, v.End, b.StartTime, b.EndTime)))
                return (null, "Sorry, this time slot was just booked by someone else. Please choose another slot.");

            var (coupon, couponDiscount, couponMsg) = await ApplyCouponAsync(req.CouponCode, v.Amount);
            if (!string.IsNullOrWhiteSpace(req.CouponCode) && coupon == null) return (null, couponMsg);
            // membership discount works like a coupon: it lowers the booking price (and so the commission)
            var discount = couponDiscount + MemberDiscount(perks, v.Amount - couponDiscount);

            // Age-restricted venues (pubs): everyone confirmed of age, and the customer's own age checked
            if (v.Facility.Category?.MinimumAge is int minAge)
            {
                if (!req.AgeConfirmed) return (null, $"Please confirm that every guest is {minAge} or older.");

                var user = await _db.Users.FindAsync(userId);
                if (user == null) return (null, "User not found.");
                if (user.DateOfBirth == null)
                {
                    var today = DateOnly.FromDateTime(DateTime.UtcNow);
                    if (req.DateOfBirth is not DateOnly dob || dob > today || dob < today.AddYears(-120))
                        return (null, "Please enter your date of birth to book this venue.");
                    // Kept even when the booking is refused, so the check can't be retried with another date
                    user.DateOfBirth = dob;
                    await _db.SaveChangesAsync();
                }
                if (AgeOn(user.DateOfBirth.Value, v.Date) < minAge)
                {
                    await tx.CommitAsync();
                    return (null, $"You must be {minAge} or older on the day of the booking to book {v.Facility.Provider!.BusinessName}.");
                }
            }

            // Pubs and similar venues need the party size, and it has to fit the table
            int? guests = null;
            if (v.Facility.Category?.AsksGuestCount == true)
            {
                if (req.Guests is null or < 1) return (null, "Please tell the venue how many guests are coming.");
                if (req.Guests > v.Facility.Capacity)
                    return (null, $"{v.Facility.Name} seats up to {v.Facility.Capacity} guests. Choose a bigger table or fewer guests.");
                guests = req.Guests;
            }

            var provider = v.Facility.Provider!;
            // Every booking is paid online with Razorpay: the venue's advance % now, the balance at the venue
            if (req.PaymentMethod != PaymentMethod.Online)
                return (null, "Bookings are paid online with Razorpay (UPI, cards, net banking). Please update the app.");
            if (!_rzp.Enabled)
                return (null, "Online payment is not set up yet. Please try again later.");

            var final = v.Amount - discount;
            var advance = final > 0 ? AdvanceFor(final, provider.AdvancePercent) : 0;
            var commissionPercent = await GetCommissionPercentAsync(v.Facility.Provider!);
            var commission = Math.Round(final * commissionPercent / 100m, 2);

            var booking = new Booking
            {
                BookingNumber = $"XS{DateTime.UtcNow:yyMMddHHmmss}{Random.Shared.Next(10, 99)}",
                UserId = userId,
                ProviderId = v.Facility.ProviderId,
                FacilityId = v.Facility.Id,
                BookingDate = v.Date,
                StartTime = v.Start,
                EndTime = v.End,
                Amount = v.Amount,
                DiscountAmount = discount,
                FinalAmount = final,
                CommissionPercent = commissionPercent,
                CommissionAmount = commission,
                ProviderEarning = final - commission,
                CurrencyCode = v.Facility.Provider!.CurrencyCode,
                CouponCode = coupon?.Code,
                AdvanceAmount = advance,
                PaymentMethod = PaymentMethod.Online,
                // a booking made free by a coupon has nothing to pay; the rest wait for the Razorpay advance
                PaymentStatus = final > 0 ? PaymentStatus.Pending : PaymentStatus.Paid,
                BookingStatus = final > 0 ? BookingStatus.Pending : BookingStatus.Confirmed,
                Guests = guests,
                Notes = req.Notes,
            };
            _db.Bookings.Add(booking);
            if (coupon != null) coupon.UsedCount++;

            if (booking.BookingStatus == BookingStatus.Confirmed)
            {
                NotifyConfirmed(booking, v.Facility);
            }

            await _db.SaveChangesAsync();
            await tx.CommitAsync();
            return (booking, null);
        }
        finally
        {
            BookingLock.Release();
        }
    }

    /// <summary>
    /// A customer paid the venue directly after the payment window ran out. If nobody else has taken the
    /// slot meanwhile, the booking is restored and marked as waiting for the venue's verification (saved
    /// immediately, under the booking lock). Returns false when the slot is no longer free.
    /// </summary>
    /// <param name="bookingStatus">Status after the restore (Pending for a direct payment the venue must verify,
    /// Confirmed for a Razorpay payment, which is already verified).</param>
    public async Task<bool> TryRestoreExpiredAsync(Booking b,
        BookingStatus bookingStatus = BookingStatus.Pending, PaymentStatus paymentStatus = PaymentStatus.Verifying)
    {
        var settings = await GetSettingsAsync();
        await BookingLock.WaitAsync();
        try
        {
            var others = await ActiveBookingsAsync(b.FacilityId, b.BookingDate, settings.PendingPaymentHoldMinutes);
            if (others.Any(o => o.Id != b.Id && Overlaps(o.StartTime, o.EndTime, b.StartTime, b.EndTime))) return false;
            b.BookingStatus = bookingStatus;
            b.PaymentStatus = paymentStatus;
            b.CancelReason = null;
            b.CancelledAt = null;
            await _db.SaveChangesAsync();
            return true;
        }
        finally
        {
            BookingLock.Release();
        }
    }

    /// <summary>Cancels unpaid online bookings whose payment window has expired (frees the slot).</summary>
    public async Task ExpireStaleAsync()
    {
        var settings = await GetSettingsAsync();
        var cutoff = DateTime.UtcNow.AddMinutes(-settings.PendingPaymentHoldMinutes);
        var stale = await _db.Bookings
            .Where(b => b.BookingStatus == BookingStatus.Pending &&
                        b.PaymentMethod != PaymentMethod.Cash &&
                        b.PaymentStatus == PaymentStatus.Pending &&
                        b.CreatedAt < cutoff)
            .ToListAsync();
        if (stale.Count == 0) return;
        foreach (var b in stale)
        {
            b.BookingStatus = BookingStatus.Cancelled;
            b.PaymentStatus = PaymentStatus.Failed;
            b.CancelReason = ExpiredReason;
            b.CancelledAt = DateTime.UtcNow;
        }
        await _db.SaveChangesAsync();
    }

    public void NotifyConfirmed(Booking booking, Facility facility)
    {
        var when = $"{booking.BookingDate:dd MMM yyyy} {Fmt(booking.StartTime)}-{Fmt(booking.EndTime)}";
        _notify.Add(booking.UserId, "Booking confirmed",
            $"Your booking for {facility.Name} at {facility.Provider?.BusinessName} on {when} is confirmed.",
            "/bookings");
        var party = booking.Guests is int g ? $", {g} guest{(g == 1 ? "" : "s")}" : "";
        if (facility.Provider?.UserId is int providerUserId)
        {
            _notify.Add(providerUserId, "New booking",
                $"{facility.Name} booked for {when}{party} (#{booking.BookingNumber}).",
                "/provider/bookings");
            _sms.ToUser(providerUserId, SmsKind.BookingVenue,
                $"X-Zone: New booking #{booking.BookingNumber} - {facility.Name}, {SmsText.When(booking)}{party}." +
                (booking.PaidAmount > 0 && booking.PaidAmount < booking.FinalAmount
                    ? $" Collect {SmsText.Money(booking.CurrencyCode, booking.FinalAmount - booking.PaidAmount)} at the venue." : ""));
        }
        _sms.ToUser(booking.UserId, SmsKind.BookingCustomer,
            $"X-Zone: Booking #{booking.BookingNumber} confirmed - {facility.Name}, {facility.Provider?.BusinessName}, {SmsText.When(booking)}." +
            (booking.PaidAmount > 0 && booking.PaidAmount < booking.FinalAmount
                ? $" Paid {SmsText.Money(booking.CurrencyCode, booking.PaidAmount)}, pay {SmsText.Money(booking.CurrencyCode, booking.FinalAmount - booking.PaidAmount)} at the venue." : ""));
    }
}
