using Microsoft.EntityFrameworkCore;
using XZone.Api.Models;
using XZone.Api.Services;

namespace XZone.Api.Data;

/// <summary>
/// Seeds master data + demo accounts on first run.
/// Drop the XZoneDb database to re-seed.
/// </summary>
public static class DbSeeder
{
    /// <param name="includeDemoData">
    /// false (live site): only settings, plans, categories, locations and one admin, who must change the
    /// password at first sign-in. true (developer machine): also demo providers, customers and bookings.
    /// </param>
    public static void Seed(AppDbContext db, string contentRoot, bool includeDemoData)
    {
        if (db.Users.Any())
        {
            SeedPubs(db, includeDemoData);
            return;
        }

        // ------------------------------------------------------------ settings & plans
        db.PlatformSettings.Add(new PlatformSetting { DefaultCommissionPercent = 10, PendingPaymentHoldMinutes = 20 });

        var free = new SubscriptionPlan { Name = "Free", MonthlyPrice = 0, CurrencyCode = "INR", ActiveDays = 14, MaxFacilities = 3, CommissionPercent = 12, Features = "Up to 3 facilities,Online bookings,Basic reports" };
        var basic = new SubscriptionPlan { Name = "Basic", MonthlyPrice = 999, CurrencyCode = "INR", ActiveDays = 30, MaxFacilities = 10, CommissionPercent = 10, Features = "Up to 10 facilities,Online bookings,Full reports,Photo gallery" };
        var pro = new SubscriptionPlan { Name = "Pro", MonthlyPrice = 2499, CurrencyCode = "INR", ActiveDays = 30, MaxFacilities = 0, CommissionPercent = 7, Features = "Unlimited facilities,Lowest commission,Featured listing eligibility,Priority support" };
        db.SubscriptionPlans.AddRange(free, basic, pro);
        // customers: a free 3-day membership trial at sign-up (days and benefits are edited under Plans)
        db.SubscriptionPlans.Add(new SubscriptionPlan { Name = "Free", Audience = PlanAudience.User, MonthlyPrice = 0, CurrencyCode = "INR", ActiveDays = 3, Features = "Free 3-day trial" });

        // ------------------------------------------------------------ categories
        Category Cat(string name, string icon, string desc) => new() { Name = name, Icon = icon, Description = desc };
        var cricket = Cat("Cricket Ground", "🏏", "Full and box cricket grounds");
        var badminton = Cat("Badminton Court", "🏸", "Indoor badminton courts");
        var pool = Cat("Pool / 8-Ball", "🎱", "Pool and 8-ball tables");
        var internet = Cat("Internet Center", "🌐", "Browsing centers and PCs");
        var gaming = Cat("Gaming Center", "🎮", "Console, PC and VR gaming");
        var cowork = Cat("Coworking Space", "💼", "Hot desks and private cabins");
        var football = Cat("Football Ground", "⚽", "Football and futsal turfs");
        var tennis = Cat("Tennis Court", "🎾", "Hard and clay tennis courts");
        var basketball = Cat("Basketball Court", "🏀", "Indoor and outdoor basketball");
        var snooker = Cat("Snooker Club", "🔴", "Snooker tables");
        var meeting = Cat("Meeting Room", "📊", "Meeting and conference rooms");
        var photo = Cat("Photography Studio", "📷", "Photo and video studios");
        var music = Cat("Music / Rehearsal Studio", "🎸", "Jam rooms and recording studios");
        db.Categories.AddRange(cricket, badminton, pool, internet, gaming, cowork, football, tennis, basketball, snooker, meeting, photo, music);

        // ------------------------------------------------------------ locations
        var india = new Country { Name = "India", Code = "IN", CurrencyCode = "INR", CurrencySymbol = "₹", Timezone = "Asia/Kolkata", InrPerUnit = 1 };
        var usa = new Country { Name = "United States", Code = "US", CurrencyCode = "USD", CurrencySymbol = "$", Timezone = "America/Chicago" };
        var uk = new Country { Name = "United Kingdom", Code = "GB", CurrencyCode = "GBP", CurrencySymbol = "£", Timezone = "Europe/London" };
        var uae = new Country { Name = "United Arab Emirates", Code = "AE", CurrencyCode = "AED", CurrencySymbol = "د.إ", Timezone = "Asia/Dubai" };
        var germany = new Country { Name = "Germany", Code = "DE", CurrencyCode = "EUR", CurrencySymbol = "€", Timezone = "Europe/Berlin" };
        db.Countries.AddRange(india, usa, uk, uae, germany);

        State St(Country c, string n) { var s = new State { Country = c, Name = n }; db.States.Add(s); return s; }
        City Ci(State s, string n) { var c = new City { State = s, Name = n }; db.Cities.Add(c); return c; }
        Area Ar(City c, string n) { var a = new Area { City = c, Name = n }; db.Areas.Add(a); return a; }

        var telangana = St(india, "Telangana");
        var karnataka = St(india, "Karnataka");
        var maharashtra = St(india, "Maharashtra");
        var texas = St(usa, "Texas");
        var california = St(usa, "California");
        var england = St(uk, "England");
        var dubaiEmirate = St(uae, "Dubai");
        var berlinState = St(germany, "Berlin");

        var hyderabad = Ci(telangana, "Hyderabad");
        var bengaluru = Ci(karnataka, "Bengaluru");
        var mumbai = Ci(maharashtra, "Mumbai");
        var houston = Ci(texas, "Houston");
        var dallas = Ci(texas, "Dallas");
        var losAngeles = Ci(california, "Los Angeles");
        var london = Ci(england, "London");
        var dubai = Ci(dubaiEmirate, "Dubai");
        var berlin = Ci(berlinState, "Berlin");

        var kukatpally = Ar(hyderabad, "Kukatpally");
        var gachibowli = Ar(hyderabad, "Gachibowli");
        Ar(hyderabad, "Madhapur"); Ar(hyderabad, "Ameerpet"); Ar(hyderabad, "Banjara Hills");
        var koramangala = Ar(bengaluru, "Koramangala");
        Ar(bengaluru, "Indiranagar"); Ar(bengaluru, "Whitefield");
        Ar(mumbai, "Andheri"); Ar(mumbai, "Bandra");
        var midtown = Ar(houston, "Midtown");
        Ar(houston, "Downtown"); Ar(dallas, "Uptown"); Ar(losAngeles, "Santa Monica");
        var camden = Ar(london, "Camden");
        Ar(london, "Shoreditch"); Ar(dubai, "Dubai Marina"); Ar(berlin, "Mitte");

        // ------------------------------------------------------------ accounts
        User NewUser(string name, string email, string mobile, string password, UserRole role) => new()
        {
            FullName = name, Email = email, Mobile = mobile, PasswordHash = PasswordHasher.Hash(password), Role = role,
            CreatedAt = DateTime.UtcNow.AddDays(-60),
        };

        var admin = NewUser("Platform Admin", "admin@xzone.com", "+91 90000 00001", "Admin@123", UserRole.Admin);
        if (!includeDemoData)
        {
            admin.MustChangePassword = true;
            db.Users.Add(admin);
            db.SaveChanges();
            SeedPlanPrices(db, includeUserPlans: false);
            SeedPubs(db, includeDemoData: false);
            return;
        }
        var ravi = NewUser("Ravi Kumar", "user@xzone.com", "+91 98765 43210", "User@123", UserRole.User);
        var sarah = NewUser("Sarah Johnson", "user2@xzone.com", "+1 713 555 0142", "User@123", UserRole.User);
        db.Users.AddRange(admin, ravi, sarah);

        Provider NewProvider(string owner, string email, string mobile, string business, string desc, Category cat,
            Country c, State s, City ci, Area a, string address, double lat, double lng, ProviderStatus status,
            SubscriptionPlan plan, bool featured = false)
        {
            var u = NewUser(owner, email, mobile, "Provider@123", UserRole.Provider);
            db.Users.Add(u);
            var p = new Provider
            {
                User = u, OwnerName = owner, Email = email, Mobile = mobile, BusinessName = business, Description = desc,
                Category = cat, Country = c, State = s, City = ci, Area = a, Address = address, Latitude = lat, Longitude = lng,
                CurrencyCode = c.CurrencyCode, Status = status, SubscriptionPlan = plan, IsFeatured = featured,
                SubscriptionValidTo = plan.MonthlyPrice > 0 ? DateTime.UtcNow.AddDays(25) : null,
                CreatedAt = DateTime.UtcNow.AddDays(-45),
                ApprovedAt = status == ProviderStatus.Approved ? DateTime.UtcNow.AddDays(-44) : null,
            };
            db.Providers.Add(p);
            return p;
        }

        var arena = NewProvider("Rajesh Reddy", "provider@xzone.com", "+91 99887 76655", "ABC Sports Arena",
            "Multi-sport arena with a floodlit cricket ground, wooden-floor badminton courts and a pool lounge. Free parking and changing rooms.",
            cricket, india, telangana, hyderabad, kukatpally, "Plot 42, KPHB Phase 3, Kukatpally", 17.4948, 78.3996,
            ProviderStatus.Approved, pro, featured: true);

        var poolClub = NewProvider("Mike Turner", "pool@xzone.com", "+1 713 555 0199", "ABC Pool Club",
            "Classic Houston pool hall with tournament-grade tables, a snooker table and a sports bar.",
            pool, usa, texas, houston, midtown, "3102 Main St, Midtown, Houston, TX", 29.7432, -95.3802,
            ProviderStatus.Approved, basic);

        var pixel = NewProvider("Emma Clarke", "gaming@xzone.com", "+44 20 7946 0958", "Pixel Gaming Lounge",
            "PS5 stations, high-end gaming PCs and VR pods in the heart of Camden.",
            gaming, uk, england, london, camden, "12 Camden High St, London NW1", 51.5390, -0.1426,
            ProviderStatus.Approved, free);

        var workhub = NewProvider("Priya Sharma", "cowork@xzone.com", "+91 98450 11223", "WorkHub Coworking",
            "Bright coworking space with hot desks, meeting rooms and a podcast studio. High-speed Wi-Fi and coffee included.",
            cowork, india, karnataka, bengaluru, koramangala, "80 Feet Rd, 4th Block, Koramangala", 12.9352, 77.6245,
            ProviderStatus.Approved, basic);

        var greenTurf = NewProvider("Kiran Rao", "pending@xzone.com", "+91 90123 45678", "Green Turf Football",
            "FIFA-quality artificial turf for 5-a-side and 7-a-side football.",
            football, india, telangana, hyderabad, gachibowli, "Survey No 12, Gachibowli", 17.4401, 78.3489,
            ProviderStatus.Pending, free);

        // Direct UPI / bank advance payment set-up (demo values - not real accounts)
        arena.AcceptsDirectPayment = true;
        arena.AdvancePercent = 30;
        arena.UpiId = "abcsportsarena@okhdfcbank";
        arena.AccountHolderName = "ABC Sports Arena";
        arena.BankName = "HDFC Bank";
        arena.AccountNumber = "50100123456789";
        arena.IfscCode = "HDFC0001234";
        arena.BranchName = "KPHB Colony, Hyderabad";
        arena.PaymentInstructions = "Pay 30% advance to confirm. Balance at the counter (cash / UPI).";

        workhub.AcceptsDirectPayment = true;
        workhub.AdvancePercent = 100;
        workhub.UpiId = "workhub.blr@okicici";
        workhub.AccountHolderName = "WorkHub Coworking LLP";

        // Sample verification document for the pending provider
        var sampleDir = Path.Combine(contentRoot, "wwwroot", "uploads", "documents", "sample");
        Directory.CreateDirectory(sampleDir);
        var samplePdf = Path.Combine(sampleDir, "business-license.pdf");
        if (!File.Exists(samplePdf)) File.WriteAllText(samplePdf, MinimalPdf("Sample Business License - Green Turf Football"));
        db.ProviderDocuments.Add(new ProviderDocument { Provider = greenTurf, DocumentType = "Business License", FileName = "business-license.pdf", FileUrl = "/uploads/documents/sample/business-license.pdf" });
        db.ProviderDocuments.Add(new ProviderDocument { Provider = arena, DocumentType = "Business License", FileName = "business-license.pdf", FileUrl = "/uploads/documents/sample/business-license.pdf", IsVerified = true });

        // ------------------------------------------------------------ facilities
        Facility Fac(Provider p, Category c, string name, decimal price, int slotMin, int capacity, string features, string desc,
            int open = 9, int close = 23)
        {
            var f = new Facility
            {
                Provider = p, Category = c, Name = name, PricePerSlot = price, SlotDurationMinutes = slotMin, Capacity = capacity,
                Features = features, Description = desc,
            };
            foreach (DayOfWeek d in Enum.GetValues(typeof(DayOfWeek)))
                f.Availability.Add(new FacilityAvailability { DayOfWeek = d, OpenTime = new TimeOnly(open, 0), CloseTime = new TimeOnly(close, 0) });
            db.Facilities.Add(f);
            return f;
        }

        var cricketGround = Fac(arena, cricket, "Cricket Ground", 1500, 60, 22, "Floodlights,Turf pitch,Scoreboard", "Full-size ground with turf pitch and floodlights.", 6, 23);
        var court1 = Fac(arena, badminton, "Badminton Court 1", 400, 60, 4, "Wooden floor,AC,Racket rental", "BWF-standard wooden court.");
        var court2 = Fac(arena, badminton, "Badminton Court 2", 400, 60, 4, "Wooden floor,AC", "BWF-standard wooden court.");
        var table1 = Fac(arena, pool, "Pool Table 1", 300, 60, 4, "9ft table,Cues provided", "Standard 8-ball table.", 10, 23);
        var table2 = Fac(arena, pool, "Pool Table 2", 350, 60, 4, "9ft tournament table,Premium cues", "Tournament-grade table.", 12, 22);
        var table3 = Fac(arena, pool, "Pool Table 3", 300, 60, 4, "9ft table", "Standard 8-ball table.", 10, 23);

        var hTable1 = Fac(poolClub, pool, "Pool Table 1", 25, 60, 4, "Diamond table,Bar service", "Diamond pro-am 9ft table.", 12, 23);
        var hTable2 = Fac(poolClub, pool, "Pool Table 2", 25, 60, 4, "Diamond table,Bar service", "Diamond pro-am 9ft table.", 12, 23);
        Fac(poolClub, snooker, "Snooker Table", 30, 60, 4, "12ft table", "Full-size snooker table.", 12, 23);

        var ps5 = Fac(pixel, gaming, "PS5 Station 1", 8, 60, 2, "65\" 4K TV,2 controllers,Latest games", "PlayStation 5 with a big-screen setup.", 10, 23);
        Fac(pixel, gaming, "Gaming PC 1", 6, 60, 1, "RTX 4080,240Hz monitor", "High-end gaming PC.", 10, 23);
        Fac(pixel, gaming, "VR Pod", 15, 30, 1, "Meta Quest 3,Free-roam area", "30-minute VR sessions.", 12, 22);

        Fac(workhub, cowork, "Hot Desk", 250, 60, 1, "Wi-Fi,Coffee,Power backup", "Flexible desk in the open area.", 8, 21);
        var meetingRoom = Fac(workhub, meeting, "Meeting Room (8 seats)", 800, 60, 8, "TV screen,Whiteboard,Video conferencing", "Private meeting room for 8.", 8, 21);
        Fac(workhub, music, "Podcast Studio", 1200, 60, 3, "3 mics,Soundproofing,Editing desk", "Acoustically treated podcast studio.", 10, 20);

        Fac(greenTurf, football, "5-a-side Turf", 1200, 60, 10, "Floodlights,Artificial grass", "5-a-side football turf.", 6, 23);

        // ------------------------------------------------------------ closures (holidays)
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        db.FacilityClosures.Add(new FacilityClosure { Provider = arena, Date = today.AddDays(10), Reason = "Annual maintenance" });
        db.FacilityClosures.Add(new FacilityClosure { Provider = arena, Facility = table3, Date = today.AddDays(4), Reason = "Cloth replacement" });

        // ------------------------------------------------------------ coupons
        db.Coupons.AddRange(
            new Coupon { Code = "WELCOME10", Description = "10% off your booking (max 200)", DiscountPercent = 10, MaxDiscount = 200, ValidFrom = today.AddDays(-30), ValidTo = today.AddDays(365) },
            new Coupon { Code = "WEEKEND20", Description = "20% off weekend games (max 500)", DiscountPercent = 20, MaxDiscount = 500, ValidFrom = today.AddDays(-30), ValidTo = today.AddDays(90), UsageLimit = 100 },
            new Coupon { Code = "OLDDEAL", Description = "Expired sample coupon", DiscountPercent = 50, MaxDiscount = 0, ValidFrom = today.AddDays(-90), ValidTo = today.AddDays(-30), IsActive = true });

        // ------------------------------------------------------------ bookings, payments, reviews
        var seq = 1;
        Booking Book(User u, Facility f, int dayOffset, int startHour, int hours, PaymentMethod method,
            BookingStatus status, PaymentStatus pay)
        {
            var p = f.Provider!;
            var amount = f.PricePerSlot * hours * 60 / f.SlotDurationMinutes;
            var commissionPct = p.SubscriptionPlan!.CommissionPercent;
            var commission = Math.Round(amount * commissionPct / 100m, 2);
            var b = new Booking
            {
                BookingNumber = $"XS{DateTime.UtcNow:yyMMdd}{seq++:D4}",
                User = u, Provider = p, Facility = f,
                BookingDate = today.AddDays(dayOffset),
                StartTime = new TimeOnly(startHour, 0),
                EndTime = new TimeOnly(startHour + hours, 0),
                Amount = amount, DiscountAmount = 0, FinalAmount = amount,
                CommissionPercent = commissionPct, CommissionAmount = commission, ProviderEarning = amount - commission,
                CurrencyCode = p.CurrencyCode, PaymentMethod = method, PaymentStatus = pay, BookingStatus = status,
                CreatedAt = DateTime.UtcNow.AddDays(Math.Min(dayOffset, 0) - 2),
            };
            if (pay is PaymentStatus.Paid or PaymentStatus.Refunded) b.PaidAmount = amount;
            if (status == BookingStatus.Cancelled)
            {
                b.CancelReason = "Change of plans";
                b.CancelledAt = DateTime.UtcNow.AddDays(-1);
            }
            db.Bookings.Add(b);
            if (pay is PaymentStatus.Paid or PaymentStatus.Refunded)
            {
                db.Payments.Add(new Payment
                {
                    Booking = b, Amount = amount, CurrencyCode = p.CurrencyCode, Method = method, Status = PaymentStatus.Paid,
                    TransactionRef = $"{(method == PaymentMethod.Cash ? "CASH" : "TXN")}{seq:D6}", CreatedAt = b.CreatedAt,
                });
            }
            if (pay == PaymentStatus.Refunded)
            {
                db.Payments.Add(new Payment
                {
                    Booking = b, Amount = -amount, CurrencyCode = p.CurrencyCode, Method = method, Status = PaymentStatus.Refunded,
                    TransactionRef = $"RFD{seq:D6}", CreatedAt = DateTime.UtcNow.AddDays(-1),
                });
            }
            return b;
        }

        var b1 = Book(ravi, table2, -5, 19, 1, PaymentMethod.Online, BookingStatus.Completed, PaymentStatus.Paid);
        var b2 = Book(ravi, court1, -2, 18, 1, PaymentMethod.Cash, BookingStatus.Completed, PaymentStatus.Paid);
        Book(ravi, table2, 1, 19, 1, PaymentMethod.Online, BookingStatus.Confirmed, PaymentStatus.Paid);
        Book(ravi, cricketGround, 3, 7, 2, PaymentMethod.Cash, BookingStatus.Confirmed, PaymentStatus.Pending);
        Book(ravi, court2, 2, 20, 1, PaymentMethod.Online, BookingStatus.Cancelled, PaymentStatus.Refunded);
        var b6 = Book(ravi, meetingRoom, -1, 11, 2, PaymentMethod.Online, BookingStatus.Completed, PaymentStatus.Paid);
        Book(ravi, table1, 1, 20, 2, PaymentMethod.Cash, BookingStatus.Confirmed, PaymentStatus.Pending);

        var b8 = Book(sarah, hTable1, -3, 20, 2, PaymentMethod.Online, BookingStatus.Completed, PaymentStatus.Paid);
        Book(sarah, hTable2, 2, 18, 1, PaymentMethod.Online, BookingStatus.Confirmed, PaymentStatus.Paid);
        Book(sarah, ps5, 1, 15, 2, PaymentMethod.Cash, BookingStatus.Confirmed, PaymentStatus.Pending);
        Book(sarah, court1, 1, 19, 1, PaymentMethod.Online, BookingStatus.Confirmed, PaymentStatus.Paid);

        // Direct UPI advance examples: one waiting for the venue to verify, one with advance received
        var upiWaiting = Book(ravi, court2, 4, 18, 1, PaymentMethod.DirectUpi, BookingStatus.Pending, PaymentStatus.Verifying);
        upiWaiting.AdvanceAmount = Math.Round(upiWaiting.FinalAmount * 0.30m, 2);
        upiWaiting.PaymentReference = "412345678901";
        upiWaiting.PaymentSubmittedAt = DateTime.UtcNow.AddMinutes(-3);
        upiWaiting.CreatedAt = DateTime.UtcNow.AddMinutes(-6);

        var upiAdvance = Book(sarah, cricketGround, 5, 17, 2, PaymentMethod.DirectUpi, BookingStatus.Confirmed, PaymentStatus.AdvancePaid);
        upiAdvance.AdvanceAmount = Math.Round(upiAdvance.FinalAmount * 0.30m, 2);
        upiAdvance.PaidAmount = upiAdvance.AdvanceAmount;
        upiAdvance.PaymentReference = "498765432109";
        upiAdvance.PaymentSubmittedAt = DateTime.UtcNow.AddDays(-1);
        db.Payments.Add(new Payment
        {
            Booking = upiAdvance, Amount = upiAdvance.AdvanceAmount, CurrencyCode = "INR", Method = PaymentMethod.DirectUpi,
            Status = PaymentStatus.Paid, TransactionRef = "498765432109", CreatedAt = DateTime.UtcNow.AddDays(-1),
        });

        db.Reviews.AddRange(
            new Review { User = ravi, Provider = arena, Booking = b1, Rating = 5, Comment = "Great tables and friendly staff. Table 2 is in perfect condition!", CreatedAt = DateTime.UtcNow.AddDays(-4) },
            new Review { User = ravi, Provider = arena, Booking = b2, Rating = 4, Comment = "Good court, AC could be stronger.", ProviderReply = "Thanks Ravi! We are upgrading the AC this month.", CreatedAt = DateTime.UtcNow.AddDays(-1) },
            new Review { User = ravi, Provider = workhub, Booking = b6, Rating = 5, Comment = "Quiet meeting room with a great screen.", CreatedAt = DateTime.UtcNow.AddHours(-12) },
            new Review { User = sarah, Provider = poolClub, Booking = b8, Rating = 4, Comment = "Classic pool hall vibes. Busy on weekends.", CreatedAt = DateTime.UtcNow.AddDays(-2) });

        // ------------------------------------------------------------ complaints & notifications
        db.Complaints.Add(new Complaint
        {
            User = sarah, Provider = poolClub, Booking = b8, Subject = "Lighting over Table 1",
            Description = "One of the lights above Pool Table 1 was flickering during my game.", CreatedAt = DateTime.UtcNow.AddDays(-2),
        });

        db.Notifications.AddRange(
            new Notification { User = ravi, Title = "Welcome to X-Zone!", Message = "Find and book courts, tables, grounds and studios near you.", Link = "/home" },
            new Notification { User = ravi, Title = "Booking confirmed", Message = "Pool Table 2 at ABC Sports Arena tomorrow 19:00-20:00 is confirmed.", Link = "/bookings" },
            new Notification { User = arena.User!, Title = "New booking", Message = "Cricket Ground booked by Ravi Kumar.", Link = "/provider/bookings" },
            new Notification { User = greenTurf.User!, Title = "Registration received", Message = "Your business is under verification. We'll notify you once it's approved.", Link = "/provider/profile" },
            new Notification { User = admin, Title = "New provider registration", Message = "Green Turf Football is waiting for approval.", Link = "/admin/providers" });

        db.SaveChanges();
        // demo customers' countries decide which membership prices they see
        ravi.CountryId = india.Id;
        sarah.CountryId = usa.Id;
        SeedPlanPrices(db, includeUserPlans: true);
        SeedPubs(db, includeDemoData: true);
    }

    /// <summary>
    /// Plans are priced in rupees (set when the plans are created above) and converted with live exchange
    /// rates. On a developer machine this also adds two sample customer memberships.
    /// </summary>
    private static void SeedPlanPrices(AppDbContext db, bool includeUserPlans)
    {
        if (!includeUserPlans) return;

        if (!db.SubscriptionPlans.Any(p => p.Audience == PlanAudience.User && p.MonthlyPrice > 0)) // sample paid memberships
        {
            db.SubscriptionPlans.AddRange(
                new SubscriptionPlan
                {
                    Name = "Gold", Audience = PlanAudience.User, MonthlyPrice = 199, CurrencyCode = PlanCatalog.BaseCurrency, ActiveDays = 30,
                    BookingDiscountPercent = 10, BookAheadDays = 30, FreeLateCancellation = true,
                    Features = "10% off every booking,Book 30 days ahead,Free late cancellation",
                },
                new SubscriptionPlan
                {
                    Name = "Platinum", Audience = PlanAudience.User, MonthlyPrice = 399, CurrencyCode = PlanCatalog.BaseCurrency, ActiveDays = 30,
                    BookingDiscountPercent = 15, BookAheadDays = 60, FreeLateCancellation = true,
                    Features = "15% off every booking,Book 60 days ahead,Free late cancellation,Priority support",
                });
        }
        db.SaveChanges();
    }

    /// <summary>
    /// Adds the Pub / Bar category and a demo pub with bookable tables.
    /// Runs on every start so a database created before pubs existed gets them too.
    /// The demo pub (and its login) is only added on a developer machine.
    /// </summary>
    private static void SeedPubs(AppDbContext db, bool includeDemoData)
    {
        const string email = "pub@xzone.com";
        var pub = db.Categories.FirstOrDefault(c => c.Name == "Pub / Bar");
        if (pub == null)
        {
            pub = new Category { Name = "Pub / Bar", Icon = "🍻", Description = "Pubs, bars and lounges: reserve a table", AsksGuestCount = true, MinimumAge = 21 };
            db.Categories.Add(pub);
        }
        if (!includeDemoData || db.Users.Any(u => u.Email == email))
        {
            db.SaveChanges();
            return;
        }

        // The demo pub needs the seeded Hyderabad location and a plan; without them only the category is added
        var area = db.Areas.Include(a => a.City!.State!.Country)
            .FirstOrDefault(a => a.Name == "Banjara Hills" && a.City!.Name == "Hyderabad");
        var plan = db.SubscriptionPlans.FirstOrDefault(p => p.Name == "Basic");
        if (area == null || plan == null)
        {
            db.SaveChanges();
            return;
        }

        var city = area.City!;
        var country = city.State!.Country!;
        var owner = new User
        {
            FullName = "Arjun Mehta", Email = email, Mobile = "+91 98490 22110",
            PasswordHash = PasswordHasher.Hash("Provider@123"), Role = UserRole.Provider,
        };
        var tapHouse = new Provider
        {
            User = owner, OwnerName = owner.FullName, Email = email, Mobile = owner.Mobile, BusinessName = "The Tap House",
            Description = "Craft beer pub with big-screen live sports, a rooftop deck and a private party lounge. Reserve a table for the evening. Entry for guests of legal drinking age only.",
            Category = pub, Country = country, State = city.State, City = city, Area = area,
            Address = "Road No 12, Banjara Hills", Latitude = 17.4126, Longitude = 78.4347,
            CurrencyCode = country.CurrencyCode, Status = ProviderStatus.Approved, SubscriptionPlan = plan, IsFeatured = true,
            SubscriptionValidTo = DateTime.UtcNow.AddDays(25), ApprovedAt = DateTime.UtcNow,
        };
        db.Providers.Add(tapHouse);

        void Table(string name, decimal price, int slotMin, int capacity, string features, string desc)
        {
            var f = new Facility
            {
                Provider = tapHouse, Category = pub, Name = name, PricePerSlot = price, SlotDurationMinutes = slotMin,
                Capacity = capacity, Features = features, Description = desc,
            };
            foreach (DayOfWeek d in Enum.GetValues(typeof(DayOfWeek)))
                f.Availability.Add(new FacilityAvailability { DayOfWeek = d, OpenTime = new TimeOnly(11, 0), CloseTime = new TimeOnly(23, 0) });
            db.Facilities.Add(f);
        }

        Table("Table for 2", 500, 120, 2, "Indoor,AC,Live sports screen", "Cosy table for two near the bar.");
        Table("Table for 4", 1000, 120, 4, "Indoor,AC,Live sports screen", "Booth table for four.");
        Table("Rooftop Table (6 seats)", 1800, 120, 6, "Rooftop,Open air,City view", "Open-air table on the rooftop deck.");
        Table("Private Party Lounge", 6000, 180, 20, "Private bar,Sound system,Up to 20 guests", "Private lounge for birthdays and team parties.");

        db.SaveChanges();
    }

    /// <summary>Tiny single-page PDF so the demo document link opens in a browser.</summary>
    private static string MinimalPdf(string text)
    {
        var content = $"BT /F1 18 Tf 72 720 Td ({text}) Tj ET";
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        };
        var sb = new System.Text.StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(sb.Length);
            sb.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = sb.Length;
        sb.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) sb.Append($"{o:D10} 00000 n \n");
        sb.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF");
        return sb.ToString();
    }
}
