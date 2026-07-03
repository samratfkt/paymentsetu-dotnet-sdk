using System;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using PaymentSetu;
using PaymentSetu.Exceptions;
using PaymentSetu.Models;
using PaymentSetu.Webhooks;

// Runnable quick-start.
//   set PAYMENTSETU_API_KEY=your_key   (Windows)
//   export PAYMENTSETU_API_KEY=your_key (Unix)
//   dotnet run --project examples/QuickStart
//
// The webhook demo runs fully offline. The create-order / check-credits calls
// only run when a real API key is present.

internal static class Program
{
    private static async Task Main()
    {
        var apiKey = Environment.GetEnvironmentVariable("PAYMENTSETU_API_KEY");

        // --- Webhook verification (offline demo) ---
        Console.WriteLine("== Webhook verification (offline) ==");
        var secret = apiKey ?? "demo_secret";
        var verifier = new WebhookVerifier(secret);

        var payload = "{\"order_id\":\"ORD123456\",\"amount\":10000,\"status\":\"success\",\"txn_utr\":\"UTR9\"}";
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        var signature = Sign(payload, timestamp, secret); // the server would send this

        var evt = verifier.ConstructEvent(payload, signature, timestamp);
        Console.WriteLine($"Verified: order={evt.OrderId} amount={evt.Amount} success={evt.IsSuccessful}\n");

        if (string.IsNullOrEmpty(apiKey))
        {
            Console.WriteLine("Set PAYMENTSETU_API_KEY to also run create-order / check-credits.");
            return;
        }

        using var client = new PaymentSetuClient(apiKey);

        // --- Check credits ---
        Console.WriteLine("== Check credits ==");
        try
        {
            var credits = await client.CheckCreditsAsync();
            Console.WriteLine($"Remaining: {credits.RemainingCredits} / {credits.TotalCredits} " +
                              $"(status: {credits.SubscriptionStatus})\n");
        }
        catch (PaymentSetuException ex)
        {
            Console.WriteLine($"Error: {ex.Message}\n");
        }

        // --- Create order ---
        Console.WriteLine("== Create order ==");
        var request = new CreateOrderRequest($"ORD{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}", 10000,
                "https://yoursite.com/success")
            .SetCustomerName("John Doe")
            .SetCustomerEmail("john@example.com")
            .SetCustomerMobile("9876543210");

        try
        {
            var order = await client.CreateOrderAsync(request);
            Console.WriteLine($"Payment URL: {order.PaymentUrl}");
        }
        catch (AlreadyPaidException)
        {
            Console.WriteLine("This order was already paid.");
        }
        catch (CreditExhaustedException)
        {
            Console.WriteLine("Out of credits — please upgrade your plan.");
        }
        catch (PaymentSetuException ex)
        {
            Console.WriteLine($"Payment error: {ex.Message}");
        }
    }

    private static string Sign(string payload, string ts, string secret)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(ts + "." + payload));
        var sb = new StringBuilder();
        foreach (var b in hash) sb.Append(b.ToString("x2"));
        return sb.ToString();
    }
}
