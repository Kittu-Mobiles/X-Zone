using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using XZone.Api.Controllers;
using XZone.Api.DTOs;
using XZone.Api.Models;

namespace XZone.Api.Services;

/// <summary>
/// What Xyra can do in X-Zone for the signed-in user: find courts, check free slots and prices, book, list bookings.
/// Each action runs the app's own controller code as that user, so prices, rules and checks are exactly the app's.
/// Xyra never pays: a new booking waits for payment and the user pays on the app's payment page (/pay/{id}).
/// </summary>
public class XyraActions
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    private readonly IServiceScopeFactory _scopes;

    public XyraActions(IServiceScopeFactory scopes) => _scopes = scopes;

    public static readonly string[] Names = { "find_courts", "free_slots", "price_check", "book_slot", "my_bookings" };

    /// <summary>Declarations for Gemini (live = voice: adds "behavior": "BLOCKING").</summary>
    public static IEnumerable<JsonObject> Declarations(bool live)
    {
        JsonObject Fn(string name, string description, JsonObject props, params string[] required)
        {
            var f = new JsonObject
            {
                ["name"] = name,
                ["description"] = description,
                ["parameters"] = new JsonObject { ["type"] = "OBJECT", ["properties"] = props, ["required"] = new JsonArray(required.Select(r => (JsonNode)r).ToArray()) },
            };
            if (live) f["behavior"] = "BLOCKING";
            return f;
        }
        JsonObject P(string type, string description) => new() { ["type"] = type, ["description"] = description };

        yield return Fn("find_courts", "Find bookable courts, grounds, tables or spaces in X-Zone. Returns up to 8 with id, name, venue, area, city, price per slot and rating.", new JsonObject
        {
            ["what"] = P("STRING", "Sport/category or name, e.g. badminton, cricket, pool, gaming, coworking (empty = anything)"),
            ["where"] = P("STRING", "Area or city, e.g. Kukatpally, Hyderabad (empty = anywhere)"),
        });
        yield return Fn("free_slots", "Free time slots of one court on a date.", new JsonObject
        {
            ["court_id"] = P("INTEGER", "id from find_courts"),
            ["date"] = P("STRING", "yyyy-MM-dd"),
        }, "court_id", "date");
        yield return Fn("price_check", "Exact price for a court and time range (also checks the booking rules). Call before book_slot and read the total and advance to the user.", new JsonObject
        {
            ["court_id"] = P("INTEGER", "id from find_courts"),
            ["date"] = P("STRING", "yyyy-MM-dd"),
            ["start"] = P("STRING", "HH:mm, start of the first slot"),
            ["end"] = P("STRING", "HH:mm, end of the last slot (several slots in a row are one booking)"),
            ["coupon"] = P("STRING", "coupon code, if the user gave one"),
        }, "court_id", "date", "start", "end");
        yield return Fn("book_slot", "Book a court for the user. Only after price_check, after reading court, date, time and total back, and after the user clearly said yes. The booking then waits for payment: the user pays in the app with the Pay now button.", new JsonObject
        {
            ["court_id"] = P("INTEGER", "id from find_courts"),
            ["date"] = P("STRING", "yyyy-MM-dd"),
            ["start"] = P("STRING", "HH:mm"),
            ["end"] = P("STRING", "HH:mm"),
            ["coupon"] = P("STRING", "coupon code, if any"),
            ["guests"] = P("INTEGER", "number of people, if the venue asks for it"),
            ["age_confirmed"] = P("BOOLEAN", "true only if the user confirmed every guest meets the venue's minimum age"),
            ["user_confirmed"] = P("BOOLEAN", "true only if the user clearly said yes to these exact details"),
        }, "court_id", "date", "start", "end", "user_confirmed");
        yield return Fn("my_bookings", "The user's own bookings.", new JsonObject
        {
            ["filter"] = P("STRING", "upcoming, past, cancelled or all"),
        });
    }

    public const string Prompt = """

        Doing things in X-Zone for the user:
        - You can find courts (find_courts), check free slots (free_slots), check the exact price (price_check), book (book_slot) and list the user's bookings (my_bookings). Use them whenever the user wants to DO something, instead of only explaining.
        - To book: find the court, check free slots for the date, run price_check, then say the court, venue, date, time and total (and the advance due now) and ask "shall I book it?". Call book_slot only after a clear yes, with user_confirmed true. Never guess a court, date or time: ask.
        - After booking, tell the user it is held for a few minutes and they finish by paying with the "Pay now" button in this chat. You never take payments or card details.
        - Cancelling and refunds: the user does it in My Bookings (tell them how). Never claim something was done unless the tool said so.
        - Read times the natural way ("6 to 7 in the evening"), never as raw ids or codes.
        """;

    /// <summary>Runs one action as the user. Returns text for the model; payPath is set when a booking awaits payment.</summary>
    public async Task<(string Result, string? PayPath)> RunAsync(string name, JsonObject args, ClaimsPrincipal user)
    {
        if (user.FindFirst("uid") == null) return ("The user is not signed in.", null);
        try
        {
            return name switch
            {
                "find_courts" => (await FindAsync(Str(args, "what"), Str(args, "where"), user), null),
                "free_slots" => (await SlotsAsync(Int(args, "court_id"), Str(args, "date"), user), null),
                "price_check" => (await QuoteAsync(args, user), null),
                "book_slot" => await BookAsync(args, user),
                "my_bookings" => (await MineAsync(Str(args, "filter"), user), null),
                _ => ("This tool is not available.", null),
            };
        }
        catch (ActionFailed e) { return ("Could not do it: " + e.Message, null); }
    }

    private class ActionFailed(string message) : Exception(message);

    private static string Str(JsonObject a, string k) => a[k]?.GetValueKind() == JsonValueKind.String ? ((string?)a[k] ?? "").Trim() : a[k]?.ToString() ?? "";
    private static int Int(JsonObject a, string k) => int.TryParse(Str(a, k), out var v) ? v : 0;

    /// <summary>Runs a controller action in-process as the user and returns its result object (or throws its error message).</summary>
    private async Task<object?> CallAsync<T>(ClaimsPrincipal user, Func<T, IServiceProvider, Task<IActionResult>> act) where T : ControllerBase
    {
        using var scope = _scopes.CreateScope();
        var c = ActivatorUtilities.CreateInstance<T>(scope.ServiceProvider);
        c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user, RequestServices = scope.ServiceProvider } };
        var r = await act(c, scope.ServiceProvider);
        if (r is ObjectResult o && (o.StatusCode ?? 200) < 400) return o.Value;
        var msg = r is ObjectResult e ? JsonSerializer.SerializeToNode(e.Value, Json)?["message"]?.ToString() : null;
        throw new ActionFailed(msg ?? "the app refused it.");
    }

    // Keeps only the named fields, so the model gets short answers.
    private static string Pick(object? value, params string[] keys)
    {
        var node = JsonSerializer.SerializeToNode(value, Json);
        JsonNode? Trim(JsonNode? n) => n is JsonObject o
            ? new JsonObject(o.Where(kv => keys.Contains(kv.Key, StringComparer.OrdinalIgnoreCase)).Select(kv => KeyValuePair.Create(kv.Key, kv.Value?.DeepClone())))
            : n?.DeepClone();
        return (node is JsonArray a ? new JsonArray(a.Select(Trim).ToArray()) : Trim(node))?.ToJsonString(Json) ?? "null";
    }

    private async Task<string> FindAsync(string what, string where, ClaimsPrincipal user)
    {
        var all = await CallAsync<ProvidersController>(user, (c, _) => c.SearchFacilities(null, null, null, null, null, what == "" ? null : what, null, null, null, null));
        var list = JsonSerializer.SerializeToNode(all, Json)!.AsArray().Where(f => where == "" ||
            new[] { "area", "city", "address", "state", "businessName" }.Any(k => f?[k]?.ToString().Contains(where, StringComparison.OrdinalIgnoreCase) == true)).Take(8).ToList();
        if (list.Count == 0) return $"No courts found{(what != "" ? $" for \"{what}\"" : "")}{(where != "" ? $" in {where}" : "")}. Try a nearby area or another word.";
        return Pick(list, "id", "name", "category", "businessName", "area", "city", "pricePerSlot", "slotDurationMinutes", "currencyCode", "rating");
    }

    private async Task<string> SlotsAsync(int id, string date, ClaimsPrincipal user)
    {
        var r = JsonSerializer.SerializeToNode(await CallAsync<ProvidersController>(user, (c, _) => c.Slots(id, date)), Json)!;
        if ((bool?)r["isClosed"] == true) return $"Closed on {date}: {r["closedReason"]}.";
        var free = r["slots"]!.AsArray().Where(s => (bool?)s?["available"] == true).Select(s => $"{s!["start"]}-{s["end"]}").ToList();
        return free.Count == 0 ? $"No free slots on {date}." : $"Free slots on {date} ({r["pricePerSlot"]} {r["currencyCode"]} each): {string.Join(", ", free)}";
    }

    private async Task<string> QuoteAsync(JsonObject a, ClaimsPrincipal user)
    {
        var q = await CallAsync<BookingsController>(user, (c, _) => c.Quote(new QuoteRequest(Int(a, "court_id"), Str(a, "date"), Str(a, "start"), Str(a, "end"), NullIfEmpty(Str(a, "coupon")))));
        return Pick(q, "facilityName", "date", "startTime", "endTime", "slots", "amount", "discountAmount", "memberDiscount", "finalAmount", "advanceAmount", "currencyCode", "couponMessage");
    }

    private async Task<(string, string?)> BookAsync(JsonObject a, ClaimsPrincipal user)
    {
        if (a["user_confirmed"]?.GetValueKind() != JsonValueKind.True) return ("Not booked: first read the details and total to the user and get a clear yes.", null);
        if (user.FindFirst("role")?.Value != "User") return ("Only customer accounts can book. This account is not a customer account.", null);
        var req = new CreateBookingRequest(Int(a, "court_id"), Str(a, "date"), Str(a, "start"), Str(a, "end"), PaymentMethod.Online,
            NullIfEmpty(Str(a, "coupon")), "Booked with Xyra", a["guests"] is null ? null : Int(a, "guests"), null,
            a["age_confirmed"]?.GetValueKind() == JsonValueKind.True);
        var b = JsonSerializer.SerializeToNode(await CallAsync<BookingsController>(user, (c, _) => c.Create(req)), Json)!;
        return ($"Booked and held for payment: booking #{b["bookingNumber"]}, {b["facilityName"]} at {b["providerName"]}, {b["bookingDate"]} {b["startTime"]}-{b["endTime"]}, total {b["finalAmount"]} {b["currencyCode"]}. " +
                "Tell the user to finish with the Pay now button in this chat within a few minutes, or the slot is released.", $"/pay/{b["id"]}");
    }

    private async Task<string> MineAsync(string filter, ClaimsPrincipal user)
    {
        var list = await CallAsync<BookingsController>(user, (c, _) => c.My(filter is "upcoming" or "past" or "cancelled" ? filter : null));
        var trimmed = JsonSerializer.SerializeToNode(list, Json)!.AsArray().Take(10).ToList();
        return trimmed.Count == 0 ? "No bookings." : Pick(trimmed, "bookingNumber", "facilityName", "providerName", "bookingDate", "startTime", "endTime", "finalAmount", "paidAmount", "currencyCode", "bookingStatus", "paymentStatus");
    }

    private static string? NullIfEmpty(string s) => s == "" ? null : s;
}
