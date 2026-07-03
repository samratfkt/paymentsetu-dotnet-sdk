# PaymentSetu .NET SDK

Official .NET SDK for the [PaymentSetu](https://paymentsetu.com) payment gateway.
Create payment links, check credits, and securely verify webhooks.

- ✅ Targets **.NET Standard 2.0** (works with .NET Framework 4.6.1+, .NET Core, .NET 5–8+) and **net8.0**
- ✅ Async/await API built on `HttpClient`
- ✅ Nullable-aware, with XML doc comments
- ✅ Typed exceptions mapped from API error codes
- ✅ Client-side validation before requests are sent
- ✅ Secure, constant-time webhook verification with replay protection
- ✅ Injectable `HttpClient` (works with `IHttpClientFactory` and unit tests)

---

## Installation

```bash
dotnet add package PaymentSetu
```

---

## Quick start

```csharp
using PaymentSetu;
using PaymentSetu.Models;

using var client = new PaymentSetuClient(
    Environment.GetEnvironmentVariable("PAYMENTSETU_API_KEY")!);

var order = await client.CreateOrderAsync(
    new CreateOrderRequest("ORD123456", 10000, "https://yoursite.com/success"));

// Redirect the customer to the hosted payment page:
// return Redirect(order.PaymentUrl);
Console.WriteLine(order.PaymentUrl);
```

> **Security:** never hard-code your API key. Load it from configuration,
> environment variables, or a secrets manager, and keep it server-side only.

---

## Configuration

```csharp
var options = new PaymentSetuOptions
{
    BaseUrl = "https://paymentsetu.com/api",     // default
    Timeout = TimeSpan.FromSeconds(30),          // default
    WebhookSecret = "your_api_key",              // defaults to the API key
};

using var client = new PaymentSetuClient("your_api_key", options);
```

`BaseUrl` must be a valid absolute URL (e.g. include the `https://` scheme) and
`Timeout` must be positive — both are validated when the client is constructed,
throwing `ConfigurationException` immediately if either is wrong.

### With dependency injection / `IHttpClientFactory`

```csharp
// Startup / Program.cs
builder.Services.AddHttpClient();

builder.Services.AddSingleton(sp =>
{
    var factory = sp.GetRequiredService<IHttpClientFactory>();
    var apiKey = builder.Configuration["PaymentSetu:ApiKey"]!;
    return new PaymentSetuClient(apiKey, httpClient: factory.CreateClient());
});
```

When you pass your own `HttpClient`, you own its lifetime and timeout, so the
client won't dispose it.

---

## Creating an order

Amounts are in **paisa** (100 = ₹1), matching the API.

```csharp
var request = new CreateOrderRequest("ORD123456", 10000, "https://yoursite.com/success")
    .SetCustomerName("John Doe")
    .SetCustomerEmail("john@example.com")
    .SetCustomerMobile("9876543210")
    .SetRemarks("Order #1234");

var order = await client.CreateOrderAsync(request);
Console.WriteLine(order.PaymentUrl);
```

Prefer rupees?

```csharp
var request = CreateOrderRequest.FromRupees("ORD123456", 100.00m, "https://yoursite.com/success");
```

The request is validated client-side (order id, amount, URL, email, mobile) and
throws `ValidationException` before any network call if something is off.

### Order-id behaviour (from the API)

- Already **paid** → throws `AlreadyPaidException` (`ErrorCode == "ALREADY_PAID"`).
- Active unpaid link, **same** amount → the existing payment URL is returned.
- Active unpaid link, **different** amount → old link cancelled, new one created.
- Expired link → old link cancelled, a new one created.

> Each successful payment-link creation consumes **1 credit**.

---

## Checking credits

```csharp
var credits = await client.CheckCreditsAsync();

credits.RemainingCredits;   // long
credits.TotalCredits;       // long
credits.UsedCredits;        // long
credits.SubscriptionStatus; // e.g. "active"
credits.ExpiresAt;          // ISO-8601 string or null
credits.IsActive;           // bool
credits.HasCredits;         // bool
```

---

## Verifying webhooks

PaymentSetu signs each webhook with
`HMAC-SHA256("{timestamp}.{raw_body}", secret)` where `secret` is your API key.
The SDK verifies this in constant time and rejects stale timestamps (replay
protection, 5-minute window by default).

**Verify against the RAW request body** — never a re-serialized object.

```csharp
using PaymentSetu;
using PaymentSetu.Exceptions;
using PaymentSetu.Webhooks;

// ASP.NET Core minimal API
app.MapPost("/webhook", async (HttpRequest req) =>
{
    using var reader = new StreamReader(req.Body);
    var rawBody = await reader.ReadToEndAsync();

    var signature = req.Headers["X-PaymentSetu-Signature"].ToString();
    var timestamp = req.Headers["X-PaymentSetu-Timestamp"].ToString();

    var verifier = new WebhookVerifier(builder.Configuration["PaymentSetu:ApiKey"]!);

    try
    {
        var evt = verifier.ConstructEvent(rawBody, signature, timestamp);

        if (evt.IsSuccessful)
        {
            // Make this idempotent — the same webhook may arrive more than once.
            // await MarkOrderPaid(evt.OrderId, evt.TxnUtr, evt.Amount); // paisa
        }

        return Results.Ok();
    }
    catch (WebhookSignatureException)
    {
        return Results.Unauthorized();
    }
});
```

`WebhookEvent` members: `OrderId`, `Amount` (paisa), `Status`, `IsSuccessful`,
`CustomerName`, `CustomerEmail`, `CustomerMobile`, `CustomerUpiId`, `TxnUtr`,
`TxnTime`, `Remark`, and `TryGetRaw(key, out JsonElement)`.

To disable the timestamp freshness check: `new WebhookVerifier(secret, 0)`.

---

## Error handling

All SDK exceptions extend `PaymentSetu.Exceptions.PaymentSetuException`.

| Exception | When |
|-----------|------|
| `ValidationException` | Invalid request parameters (thrown before the network call) |
| `AlreadyPaidException` | Order already paid (`ALREADY_PAID`) |
| `CreditExhaustedException` | Out of credits (`CREDIT_EXHAUSTED`) |
| `AuthenticationException` | API key rejected (HTTP 401/403) |
| `ApiException` | Any other API-level failure — see `ErrorCode`, `HttpStatusCode`, `ResponseData` |
| `NetworkException` | Request could not be completed (timeout, DNS, connection) — outcome unknown |
| `WebhookSignatureException` | Webhook failed verification |
| `ConfigurationException` | SDK misconfigured (e.g. missing API key) |

```csharp
try
{
    var order = await client.CreateOrderAsync(request);
}
catch (AlreadyPaidException)
{
    // handle already-paid
}
catch (CreditExhaustedException)
{
    // prompt to upgrade
}
catch (PaymentSetuException ex)
{
    // any other SDK error
    logger.LogError(ex, "PaymentSetu error");
}
```

---

## Integration flow

1. **Create order** → get the payment URL.
2. **Redirect** the customer to the payment URL.
3. Customer pays via UPI QR.
4. Receive the **webhook** notification.
5. **Verify** the webhook signature.
6. Update the order status in your database (idempotently).

---

## Building & testing

```bash
# build the library
dotnet build src/PaymentSetu

# run the test suite (offline — mock HTTP handler, no real credits used)
dotnet run --project tests/PaymentSetu.Tests

# run the quick-start example (webhook demo runs offline)
dotnet run --project examples/QuickStart
```

If you don't have the .NET SDK installed, get it from
[dotnet.microsoft.com/download](https://dotnet.microsoft.com/download) (SDK,
not just the runtime — `dotnet build`/`test`/`pack` all require it).

---

## Publishing to NuGet

1. Bump `<Version>` in `src/PaymentSetu/PaymentSetu.csproj`.
2. Pack the release build:
   ```bash
   dotnet pack src/PaymentSetu -c Release -o ./nupkg
   ```
   This produces `nupkg/PaymentSetu.<version>.nupkg`, targeting both
   `netstandard2.0` and `net8.0`, with the README and XML docs embedded.
3. Push it:
   ```bash
   dotnet nuget push ./nupkg/PaymentSetu.<version>.nupkg \
     --api-key $NUGET_API_KEY \
     --source https://api.nuget.org/v3/index.json
   ```
4. Tag the release in git (`git tag v<version> && git push --tags`) so the
   package version matches a source snapshot.

`*.nupkg` files are already covered by `.gitignore` — don't commit built
packages.

---

## Requirements

- .NET Standard 2.0+ consumer (.NET Framework 4.6.1+, .NET Core 2.0+, .NET 5–8+)
- The .NET SDK (not just the runtime) to build from source

## License

MIT — see [LICENSE](LICENSE).
