using Microsoft.EntityFrameworkCore;
using XZone.Api.Models;
using XZone.Api.Services;

namespace XZone.Api.Data;

public class AppDbContext : DbContext
{
    private readonly PushQueue _push;

    public AppDbContext(DbContextOptions<AppDbContext> options, PushQueue push) : base(options) => _push = push;

    public DbSet<Country> Countries => Set<Country>();
    public DbSet<State> States => Set<State>();
    public DbSet<City> Cities => Set<City>();
    public DbSet<Area> Areas => Set<Area>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<SubscriptionPlan> SubscriptionPlans => Set<SubscriptionPlan>();
    public DbSet<Provider> Providers => Set<Provider>();
    public DbSet<ProviderDocument> ProviderDocuments => Set<ProviderDocument>();
    public DbSet<ProviderMedia> ProviderMedia => Set<ProviderMedia>();
    public DbSet<Facility> Facilities => Set<Facility>();
    public DbSet<FacilityAvailability> FacilityAvailabilities => Set<FacilityAvailability>();
    public DbSet<FacilityClosure> FacilityClosures => Set<FacilityClosure>();
    public DbSet<Booking> Bookings => Set<Booking>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<PaymentProof> PaymentProofs => Set<PaymentProof>();
    public DbSet<Refund> Refunds => Set<Refund>();
    public DbSet<ProviderSettlement> ProviderSettlements => Set<ProviderSettlement>();
    public DbSet<Review> Reviews => Set<Review>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<PushSubscription> PushSubscriptions => Set<PushSubscription>();
    public DbSet<FcmToken> FcmTokens => Set<FcmToken>();
    public DbSet<Complaint> Complaints => Set<Complaint>();
    public DbSet<Coupon> Coupons => Set<Coupon>();
    public DbSet<PlatformSetting> PlatformSettings => Set<PlatformSetting>();
    public DbSet<CategoryLocationRule> CategoryLocationRules => Set<CategoryLocationRule>();
    public DbSet<PlanPrice> PlanPrices => Set<PlanPrice>();
    public DbSet<PlanPayment> PlanPayments => Set<PlanPayment>();

    // Every notification that reaches the database is also sent as a Web Push,
    // so callers of NotificationService.Add need no extra code.
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        var added = AddedNotifications();
        var result = base.SaveChanges(acceptAllChangesOnSuccess);
        added.ForEach(_push.Enqueue);
        return result;
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        var added = AddedNotifications();
        var result = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        added.ForEach(_push.Enqueue);
        return result;
    }

    private List<Notification> AddedNotifications() =>
        ChangeTracker.Entries<Notification>().Where(e => e.State == EntityState.Added).Select(e => e.Entity).ToList();

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        builder.Properties<decimal>().HavePrecision(18, 2);
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        b.Entity<User>().HasIndex(u => u.Email).IsUnique();
        b.Entity<User>().Property(u => u.Email).HasMaxLength(200);
        b.Entity<User>()
            .HasOne(u => u.Provider)
            .WithOne(p => p.User)
            .HasForeignKey<Provider>(p => p.UserId);

        b.Entity<Coupon>().HasIndex(c => c.Code).IsUnique();
        b.Entity<Coupon>().Property(c => c.Code).HasMaxLength(50);

        b.Entity<Booking>().HasIndex(x => x.BookingNumber).IsUnique();
        b.Entity<Booking>().Property(x => x.BookingNumber).HasMaxLength(30);
        b.Entity<Booking>().HasIndex(x => new { x.FacilityId, x.BookingDate });

        b.Entity<Review>().HasIndex(r => r.BookingId);

        // one rule per service per place; HasFilter(null) so country-level rules (null state/city) are unique too
        b.Entity<CategoryLocationRule>()
            .HasIndex(r => new { r.CategoryId, r.CountryId, r.StateId, r.CityId })
            .IsUnique()
            .HasFilter(null);

        b.Entity<PlanPrice>().HasIndex(x => new { x.SubscriptionPlanId, x.CountryId }).IsUnique();
        b.Entity<PlanPayment>().HasIndex(x => new { x.Status, x.SubmittedAt });
        b.Entity<PlanPayment>().HasIndex(x => x.UserId);
        b.Entity<PlanPayment>().Property(x => x.PlanName).HasMaxLength(100);
        b.Entity<PlanPayment>().Property(x => x.CurrencyCode).HasMaxLength(10);
        b.Entity<PlanPayment>().Property(x => x.Reference).HasMaxLength(100);
        b.Entity<PlanPayment>().Property(x => x.ProofFileName).HasMaxLength(260);
        b.Entity<PlanPayment>().Property(x => x.ProofContentType).HasMaxLength(100);
        b.Entity<PlanPayment>().Property(x => x.Gateway).HasMaxLength(20);
        b.Entity<PlatformSetting>().Property(x => x.RazorpayKeyId).HasMaxLength(100);
        b.Entity<PlatformSetting>().Property(x => x.RazorpayKeySecret).HasMaxLength(200);
        b.Entity<PlatformSetting>().Property(x => x.RazorpayWebhookSecret).HasMaxLength(200);
        b.Entity<PlatformSetting>().Property(x => x.SmtpHost).HasMaxLength(200);
        b.Entity<PlatformSetting>().Property(x => x.SmtpUser).HasMaxLength(200);
        b.Entity<PlatformSetting>().Property(x => x.SmtpPassword).HasMaxLength(500);
        b.Entity<PlatformSetting>().Property(x => x.SmtpFrom).HasMaxLength(200);
        b.Entity<PlatformSetting>().Property(x => x.TwilioAccountSid).HasMaxLength(64);
        b.Entity<PlatformSetting>().Property(x => x.TwilioAuthToken).HasMaxLength(200);
        b.Entity<PlatformSetting>().Property(x => x.ZiaGeminiKey).HasMaxLength(500);
        b.Entity<PlatformSetting>().Property(x => x.ZiaAnthropicKey).HasMaxLength(500);
        b.Entity<PlatformSetting>().Property(x => x.TwilioSmsFrom).HasMaxLength(32);
        b.Entity<PlatformSetting>().Property(x => x.TwilioWhatsAppFrom).HasMaxLength(32);
        b.Entity<PlatformSetting>().Property(x => x.TwilioChannel).HasMaxLength(16);
        b.Entity<PlatformSetting>().Property(x => x.TwilioDefaultDialCode).HasMaxLength(8);
        b.Entity<PlanPayment>().Property(x => x.GatewayOrderId).HasMaxLength(50);
        b.Entity<PlanPayment>().HasIndex(x => x.GatewayOrderId).IsUnique().HasFilter("[GatewayOrderId] IS NOT NULL");
        // exchange rates need more than 2 decimals (e.g. 1 IDR = ₹0.0052)
        b.Entity<Country>().Property(c => c.InrPerUnit).HasPrecision(18, 6);
        b.Entity<Country>().Property(c => c.AutoInrPerUnit).HasPrecision(18, 6);

        b.Entity<Booking>()
            .HasOne(x => x.PaymentProof)
            .WithOne(p => p.Booking)
            .HasForeignKey<PaymentProof>(p => p.BookingId);
        b.Entity<PaymentProof>().Property(p => p.FileName).HasMaxLength(260);
        b.Entity<PaymentProof>().Property(p => p.ContentType).HasMaxLength(100);

        // Razorpay: an order is recorded once, even when the browser and the webhook report it together
        b.Entity<Payment>().Property(x => x.GatewayOrderId).HasMaxLength(50);
        b.Entity<Payment>().Property(x => x.GatewayCurrency).HasMaxLength(10);
        b.Entity<Payment>().HasIndex(x => x.GatewayOrderId).IsUnique().HasFilter("[GatewayOrderId] IS NOT NULL");

        b.Entity<Refund>().Property(x => x.CurrencyCode).HasMaxLength(10);
        b.Entity<Refund>().Property(x => x.Reason).HasMaxLength(500);
        b.Entity<Refund>().Property(x => x.GatewayRefundId).HasMaxLength(50);
        b.Entity<Refund>().Property(x => x.FailureReason).HasMaxLength(500);
        b.Entity<Refund>().Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Entity<Refund>().Property(x => x.InitiatedBy).HasConversion<string>().HasMaxLength(20);
        b.Entity<Refund>().HasIndex(x => x.BookingId);
        b.Entity<Refund>().HasIndex(x => x.GatewayRefundId);

        b.Entity<ProviderSettlement>().Property(x => x.CurrencyCode).HasMaxLength(10);
        b.Entity<ProviderSettlement>().Property(x => x.Reference).HasMaxLength(100);
        b.Entity<ProviderSettlement>().Property(x => x.Note).HasMaxLength(500);
        b.Entity<ProviderSettlement>().HasIndex(x => x.ProviderId);

        b.Entity<PushSubscription>().Property(s => s.Endpoint).HasMaxLength(1000);
        b.Entity<FcmToken>().Property(t => t.Token).HasMaxLength(500);
        b.Entity<FcmToken>().Property(t => t.Platform).HasMaxLength(20);
        b.Entity<FcmToken>().HasIndex(t => t.Token).IsUnique();
        b.Entity<FcmToken>().HasIndex(t => t.UserId);

        // Store enums as readable strings in DB
        b.Entity<User>().Property(x => x.Role).HasConversion<string>().HasMaxLength(20);
        b.Entity<Provider>().Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Entity<Facility>().Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Entity<Booking>().Property(x => x.BookingStatus).HasConversion<string>().HasMaxLength(20);
        b.Entity<Booking>().Property(x => x.PaymentStatus).HasConversion<string>().HasMaxLength(20);
        b.Entity<Booking>().Property(x => x.PaymentMethod).HasConversion<string>().HasMaxLength(20);
        b.Entity<Payment>().Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Entity<Payment>().Property(x => x.Method).HasConversion<string>().HasMaxLength(20);
        b.Entity<ProviderMedia>().Property(x => x.MediaType).HasConversion<string>().HasMaxLength(20);
        b.Entity<Complaint>().Property(x => x.Status).HasConversion<string>().HasMaxLength(20);

        // SQL Server does not allow multiple cascade paths - use Restrict everywhere
        // (the application soft-deletes / cleans up children explicitly).
        foreach (var fk in b.Model.GetEntityTypes().SelectMany(e => e.GetForeignKeys()))
        {
            fk.DeleteBehavior = DeleteBehavior.Restrict;
        }

        // Custom country prices belong to their plan only (one cascade path): removing one from a plan,
        // or deleting the plan, deletes those rows. Matches ON DELETE CASCADE on the PlanPrices table.
        b.Entity<PlanPrice>()
            .HasOne(x => x.SubscriptionPlan)
            .WithMany(p => p.Prices)
            .HasForeignKey(x => x.SubscriptionPlanId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
