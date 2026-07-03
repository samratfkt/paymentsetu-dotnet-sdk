using System;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using PaymentSetu;
using PaymentSetu.Exceptions;
using PaymentSetu.Models;
using PaymentSetu.Webhooks;

namespace PaymentSetu.Tests
{
    internal static class Program
    {
        private static int _passed;
        private static int _failed;

        private static async Task<int> Main()
        {
            Console.WriteLine("\nPaymentSetu .NET SDK — test suite");
            Console.WriteLine(new string('=', 60) + "\n");

            Section("PaymentSetuOptions / client config");
            Test("rejects an empty API key", () =>
                AssertThrows<ConfigurationException>(() => new PaymentSetuClient("   ")));
            Test("rejects a non-positive timeout", () =>
                AssertThrows<ConfigurationException>(() =>
                    new PaymentSetuClient("k", new PaymentSetuOptions { Timeout = TimeSpan.Zero })));
            Test("rejects a malformed (schemeless) BaseUrl", () =>
                AssertThrows<ConfigurationException>(() =>
                    new PaymentSetuClient("k", new PaymentSetuOptions { BaseUrl = "paymentsetu.com/api" })));

            Section("CreateOrderRequest validation");
            Test("valid request builds the expected payload", () =>
            {
                var p = new CreateOrderRequest("ORD1", 10000, "https://s.com/ok")
                    .SetCustomerName("John").SetCustomerEmail("john@example.com")
                    .SetCustomerMobile("9876543210").SetRemarks("hi").ToPayload();
                AssertEqual("ORD1", p["order_id"]);
                AssertEqual(10000L, p["amount"]);
                AssertEqual("9876543210", p["customer_mobile"]);
            });
            Test("omits empty optional fields", () =>
            {
                var p = new CreateOrderRequest("ORD1", 100, "https://s.com/ok").ToPayload();
                AssertTrue(!p.ContainsKey("customer_name"), "customer_name should be absent");
            });
            Test("rejects an empty order id", () =>
                AssertThrows<ValidationException>(() =>
                    new CreateOrderRequest("  ", 100, "https://s.com/ok").ToPayload()));
            Test("rejects a non-positive amount", () =>
                AssertThrows<ValidationException>(() =>
                    new CreateOrderRequest("ORD1", 0, "https://s.com/ok").ToPayload()));
            Test("rejects an invalid redirect url", () =>
                AssertThrows<ValidationException>(() =>
                    new CreateOrderRequest("ORD1", 100, "not-a-url").ToPayload()));
            Test("rejects an invalid email", () =>
                AssertThrows<ValidationException>(() =>
                    new CreateOrderRequest("ORD1", 100, "https://s.com/ok").SetCustomerEmail("nope").ToPayload()));
            Test("rejects a non-10-digit mobile", () =>
                AssertThrows<ValidationException>(() =>
                    new CreateOrderRequest("ORD1", 100, "https://s.com/ok").SetCustomerMobile("12345").ToPayload()));
            Test("FromRupees converts to paisa", () =>
            {
                var p = CreateOrderRequest.FromRupees("ORD1", 100.50m, "https://s.com/ok").ToPayload();
                AssertEqual(10050L, p["amount"]);
            });

            Section("PaymentSetuClient.CreateOrderAsync");
            await TestAsync("returns payment url and sends the correct request", async () =>
            {
                var handler = new MockHttpMessageHandler(HttpStatusCode.OK,
                    "{\"status\":true,\"payment_url\":\"https://paymentsetu.com/pay/abc123\"}");
                var client = new PaymentSetuClient("secretkey", null, new HttpClient(handler));

                var order = await client.CreateOrderAsync(new CreateOrderRequest("ORD1", 10000, "https://s.com/ok"));
                AssertEqual("https://paymentsetu.com/pay/abc123", order.PaymentUrl);
                AssertEqual("POST", handler.LastRequest!.Method.Method);
                AssertEqual("https://paymentsetu.com/api/create_order", handler.LastRequest!.RequestUri!.ToString());
                AssertEqual("Bearer secretkey", handler.LastRequest!.Headers.Authorization!.ToString());
                AssertTrue(handler.LastRequestBody!.Contains("\"order_id\":\"ORD1\""), "body should contain order_id");
            });
            await TestAsync("maps ALREADY_PAID", async () =>
            {
                var handler = new MockHttpMessageHandler(HttpStatusCode.OK,
                    "{\"status\":false,\"msg\":\"Order already paid.\",\"error_code\":\"ALREADY_PAID\"}");
                var client = new PaymentSetuClient("k", null, new HttpClient(handler));
                await AssertThrowsAsync<AlreadyPaidException>(() =>
                    client.CreateOrderAsync(new CreateOrderRequest("ORD1", 100, "https://s/ok")));
            });
            await TestAsync("maps CREDIT_EXHAUSTED and exposes error code", async () =>
            {
                var handler = new MockHttpMessageHandler(HttpStatusCode.OK,
                    "{\"status\":false,\"msg\":\"Credit exhausted.\",\"error_code\":\"CREDIT_EXHAUSTED\"}");
                var client = new PaymentSetuClient("k", null, new HttpClient(handler));
                try
                {
                    await client.CreateOrderAsync(new CreateOrderRequest("ORD1", 100, "https://s/ok"));
                    throw new Exception("expected exception");
                }
                catch (CreditExhaustedException ex)
                {
                    AssertEqual("CREDIT_EXHAUSTED", ex.ErrorCode);
                    AssertEqual("Credit exhausted.", ex.Message);
                }
            });
            await TestAsync("maps 401 to AuthenticationException", async () =>
            {
                var handler = new MockHttpMessageHandler(HttpStatusCode.Unauthorized,
                    "{\"status\":false,\"msg\":\"bad key\"}");
                var client = new PaymentSetuClient("k", null, new HttpClient(handler));
                await AssertThrowsAsync<AuthenticationException>(() =>
                    client.CreateOrderAsync(new CreateOrderRequest("ORD1", 100, "https://s/ok")));
            });
            await TestAsync("generic API error throws ApiException", async () =>
            {
                var handler = new MockHttpMessageHandler(HttpStatusCode.OK, "{\"status\":false,\"msg\":\"boom\"}");
                var client = new PaymentSetuClient("k", null, new HttpClient(handler));
                await AssertThrowsAsync<ApiException>(() =>
                    client.CreateOrderAsync(new CreateOrderRequest("ORD1", 100, "https://s/ok")));
            });
            await TestAsync("non-JSON response throws ApiException", async () =>
            {
                var handler = new MockHttpMessageHandler(HttpStatusCode.OK, "<html>error</html>");
                var client = new PaymentSetuClient("k", null, new HttpClient(handler));
                await AssertThrowsAsync<ApiException>(() =>
                    client.CreateOrderAsync(new CreateOrderRequest("ORD1", 100, "https://s/ok")));
            });
            await TestAsync("success without payment_url throws ApiException", async () =>
            {
                var handler = new MockHttpMessageHandler(HttpStatusCode.OK, "{\"status\":true}");
                var client = new PaymentSetuClient("k", null, new HttpClient(handler));
                await AssertThrowsAsync<ApiException>(() =>
                    client.CreateOrderAsync(new CreateOrderRequest("ORD1", 100, "https://s/ok")));
            });
            await TestAsync("transport failure surfaces as NetworkException", async () =>
            {
                var client = new PaymentSetuClient("k", null, new HttpClient(new ThrowingHttpMessageHandler()));
                await AssertThrowsAsync<NetworkException>(() =>
                    client.CreateOrderAsync(new CreateOrderRequest("ORD1", 100, "https://s/ok")));
            });

            Section("PaymentSetuClient.CheckCreditsAsync");
            await TestAsync("parses the credits response", async () =>
            {
                var handler = new MockHttpMessageHandler(HttpStatusCode.OK,
                    "{\"status\":true,\"credits\":{\"remaining_credits\":450,\"total_credits\":500," +
                    "\"used_credits\":50,\"subscription_status\":\"active\",\"expires_at\":\"2025-01-07T00:00:00+00:00\"}}");
                var client = new PaymentSetuClient("k", null, new HttpClient(handler));
                var credits = await client.CheckCreditsAsync();
                AssertEqual(450L, credits.RemainingCredits);
                AssertEqual(500L, credits.TotalCredits);
                AssertTrue(credits.IsActive, "should be active");
                AssertTrue(credits.HasCredits, "should have credits");
                AssertEqual("GET", handler.LastRequest!.Method.Method);
                AssertEqual("https://paymentsetu.com/api/check_credits", handler.LastRequest!.RequestUri!.ToString());
            });
            await TestAsync("HasCredits false at zero", async () =>
            {
                var handler = new MockHttpMessageHandler(HttpStatusCode.OK,
                    "{\"status\":true,\"credits\":{\"remaining_credits\":0,\"total_credits\":500,\"used_credits\":500}}");
                var client = new PaymentSetuClient("k", null, new HttpClient(handler));
                var credits = await client.CheckCreditsAsync();
                AssertTrue(!credits.HasCredits, "expected no credits");
            });

            Section("Webhook verification");
            const string secret = "d247dcb89540943f3da2744cb1b5771b1e9108ae45056f9f";
            string payload = "{\"order_id\":\"ORD123456\",\"amount\":10000,\"status\":\"success\",\"txn_utr\":\"UTR123456789\"}";
            string ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
            string goodSig = Sign(payload, ts, secret);

            Test("accepts a valid signature and parses the event", () =>
            {
                var evt = new WebhookVerifier(secret).ConstructEvent(payload, goodSig, ts);
                AssertEqual("ORD123456", evt.OrderId);
                AssertEqual(10000L, evt.Amount);
                AssertTrue(evt.IsSuccessful, "should be successful");
                AssertEqual("UTR123456789", evt.TxnUtr);
            });
            Test("IsValid returns true for a good signature", () =>
                AssertTrue(new WebhookVerifier(secret).IsValid(payload, goodSig, ts), "should be valid"));
            Test("rejects a tampered payload", () =>
                AssertThrows<WebhookSignatureException>(() =>
                    new WebhookVerifier(secret).ConstructEvent("{\"order_id\":\"HACKED\"}", goodSig, ts)));
            Test("rejects a wrong secret", () =>
                AssertThrows<WebhookSignatureException>(() =>
                    new WebhookVerifier("wrong").ConstructEvent(payload, goodSig, ts)));
            Test("rejects a missing signature", () =>
                AssertThrows<WebhookSignatureException>(() =>
                    new WebhookVerifier(secret).ConstructEvent(payload, "", ts)));
            Test("rejects a replayed (stale) timestamp", () =>
            {
                string oldTs = (DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 10000).ToString();
                string sig = Sign(payload, oldTs, secret);
                AssertThrows<WebhookSignatureException>(() =>
                    new WebhookVerifier(secret, 300).ConstructEvent(payload, sig, oldTs));
            });
            Test("tolerance 0 disables the freshness check", () =>
            {
                string oldTs = (DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 10000).ToString();
                string sig = Sign(payload, oldTs, secret);
                var evt = new WebhookVerifier(secret, 0).ConstructEvent(payload, sig, oldTs);
                AssertEqual("ORD123456", evt.OrderId);
            });
            Test("explicit null fields are exposed as null (not empty string)", () =>
            {
                string p2 = "{\"order_id\":\"ORD1\",\"amount\":100,\"status\":\"success\",\"customer_upi_id\":null}";
                string t2 = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
                string s2 = Sign(p2, t2, secret);
                var evt = new WebhookVerifier(secret).ConstructEvent(p2, s2, t2);
                AssertTrue(evt.CustomerUpiId == null, "customer_upi_id should be null");
                AssertTrue(evt.CustomerName == null, "missing customer_name should be null");
            });
            Test("differing-length signature is rejected without throwing", () =>
                AssertTrue(!new WebhookVerifier(secret).IsValid(payload, "short", ts), "should be invalid"));
            Test("rejects an empty secret", () =>
                AssertThrows<WebhookSignatureException>(() => new WebhookVerifier("")));

            Console.WriteLine("\n" + new string('=', 60));
            Console.WriteLine($"Total: {_passed + _failed}   Passed: {_passed}   Failed: {_failed}");
            return _failed > 0 ? 1 : 0;
        }

        private static string Sign(string payload, string ts, string secret)
        {
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
            var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(ts + "." + payload));
            var sb = new StringBuilder();
            foreach (var b in hash) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        // ---- tiny test harness ----

        private static void Section(string name) => Console.WriteLine(name);

        private static void Test(string name, Action fn)
        {
            try { fn(); Pass(name); }
            catch (Exception ex) { Fail(name, ex); }
        }

        private static async Task TestAsync(string name, Func<Task> fn)
        {
            try { await fn(); Pass(name); }
            catch (Exception ex) { Fail(name, ex); }
        }

        private static void Pass(string name) { _passed++; Console.WriteLine($"  PASS  {name}"); }

        private static void Fail(string name, Exception ex)
        {
            _failed++;
            Console.WriteLine($"  FAIL  {name}  -> {ex.GetType().Name}: {ex.Message}");
        }

        private static void AssertTrue(bool cond, string msg)
        {
            if (!cond) throw new Exception(msg);
        }

        private static void AssertEqual(object? expected, object? actual)
        {
            if (!Equals(expected, actual))
                throw new Exception($"expected {expected ?? "null"} got {actual ?? "null"}");
        }

        private static void AssertThrows<T>(Action fn) where T : Exception
        {
            try { fn(); }
            catch (T) { return; }
            catch (Exception ex) { throw new Exception($"expected {typeof(T).Name} but got {ex.GetType().Name}"); }
            throw new Exception($"expected {typeof(T).Name} but nothing was thrown");
        }

        private static async Task AssertThrowsAsync<T>(Func<Task> fn) where T : Exception
        {
            try { await fn(); }
            catch (T) { return; }
            catch (Exception ex) { throw new Exception($"expected {typeof(T).Name} but got {ex.GetType().Name}"); }
            throw new Exception($"expected {typeof(T).Name} but nothing was thrown");
        }
    }
}
