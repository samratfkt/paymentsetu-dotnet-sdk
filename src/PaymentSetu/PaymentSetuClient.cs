using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PaymentSetu.Exceptions;
using PaymentSetu.Models;
using PaymentSetu.Webhooks;

namespace PaymentSetu
{
    /// <summary>
    /// Entry point for the PaymentSetu SDK.
    /// </summary>
    /// <example>
    /// var client = new PaymentSetuClient("your_api_key");
    /// var order = await client.CreateOrderAsync(
    ///     new CreateOrderRequest("ORD123", 10000, "https://site/success"));
    /// // redirect the customer to order.PaymentUrl
    /// </example>
    public sealed class PaymentSetuClient : IDisposable
    {
        /// <summary>SDK version, sent in the User-Agent header.</summary>
        public const string Version = "1.0.0";

        private readonly string _apiKey;
        private readonly PaymentSetuOptions _options;
        private readonly string _baseUrl;
        private readonly HttpClient _http;
        private readonly bool _ownsHttpClient;

        /// <param name="apiKey">Your PaymentSetu API key.</param>
        /// <param name="options">Optional configuration.</param>
        /// <param name="httpClient">
        /// Optional custom <see cref="HttpClient"/> (e.g. one backed by a mock
        /// handler for testing, or an <c>IHttpClientFactory</c> instance). When
        /// supplied, the caller owns its lifetime and timeout.
        /// </param>
        public PaymentSetuClient(string apiKey, PaymentSetuOptions? options = null, HttpClient? httpClient = null)
        {
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                throw new ConfigurationException("API key is required. Get one from your PaymentSetu dashboard.");
            }
            _apiKey = apiKey.Trim();

            _options = options ?? new PaymentSetuOptions();
            _options.Validate();
            _baseUrl = _options.NormalizedBaseUrl;

            if (httpClient != null)
            {
                _http = httpClient;
                _ownsHttpClient = false;
            }
            else
            {
                _http = new HttpClient { Timeout = _options.Timeout };
                _ownsHttpClient = true;
            }
        }

        /// <summary>Create a payment link for an order.</summary>
        /// <exception cref="AlreadyPaidException"/>
        /// <exception cref="CreditExhaustedException"/>
        /// <exception cref="AuthenticationException"/>
        /// <exception cref="ApiException"/>
        /// <exception cref="ValidationException"/>
        /// <exception cref="NetworkException"/>
        public async Task<OrderResponse> CreateOrderAsync(
            CreateOrderRequest request, CancellationToken cancellationToken = default)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));

            var payload = request.ToPayload();
            var (root, _) = await SendAsync(HttpMethod.Post, "/create_order", payload, cancellationToken)
                .ConfigureAwait(false);

            string paymentUrl = "";
            if (root.TryGetProperty("payment_url", out var urlEl) && urlEl.ValueKind == JsonValueKind.String)
            {
                paymentUrl = urlEl.GetString() ?? "";
            }

            if (paymentUrl.Length == 0)
            {
                throw new ApiException(
                    "API reported success but no payment_url was returned.",
                    httpStatusCode: 200,
                    responseData: ToDictionary(root));
            }

            return new OrderResponse(paymentUrl, ToDictionary(root));
        }

        /// <summary>Fetch the current credit balance and subscription status.</summary>
        /// <exception cref="AuthenticationException"/>
        /// <exception cref="ApiException"/>
        /// <exception cref="NetworkException"/>
        public async Task<Credits> CheckCreditsAsync(CancellationToken cancellationToken = default)
        {
            var (root, _) = await SendAsync(HttpMethod.Get, "/check_credits", null, cancellationToken)
                .ConfigureAwait(false);

            if (!root.TryGetProperty("credits", out var credits) || credits.ValueKind != JsonValueKind.Object)
            {
                throw new ApiException(
                    "API response did not contain a credits object.",
                    httpStatusCode: 200,
                    responseData: ToDictionary(root));
            }

            return Credits.FromJson(credits);
        }

        /// <summary>Get a webhook verifier configured with this client's webhook secret.</summary>
        public WebhookVerifier CreateWebhookVerifier(int toleranceSeconds = 300)
        {
            var secret = string.IsNullOrEmpty(_options.WebhookSecret) ? _apiKey : _options.WebhookSecret!;
            return new WebhookVerifier(secret, toleranceSeconds);
        }

        private async Task<(JsonElement Root, int StatusCode)> SendAsync(
            HttpMethod method, string path, IDictionary<string, object>? body, CancellationToken cancellationToken)
        {
            var url = _baseUrl + path;

            using var message = new HttpRequestMessage(method, url);
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
            message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            message.Headers.TryAddWithoutValidation("User-Agent", "paymentsetu-dotnet-sdk/" + Version);

            if (body != null)
            {
                var json = JsonSerializer.Serialize(body);
                message.Content = new StringContent(json, Encoding.UTF8, "application/json");
            }

            HttpResponseMessage response;
            string rawBody;
            try
            {
                response = await _http.SendAsync(message, cancellationToken).ConfigureAwait(false);
#if NET6_0_OR_GREATER
                rawBody = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
#else
                rawBody = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
#endif
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new NetworkException($"Request to {url} timed out.");
            }
            catch (HttpRequestException ex)
            {
                throw new NetworkException($"HTTP request to {url} failed: {ex.Message}", ex);
            }

            var statusCode = (int)response.StatusCode;
            response.Dispose();

            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(rawBody);
            }
            catch (JsonException)
            {
                throw new ApiException(
                    $"Unexpected non-JSON response from API (HTTP {statusCode}).",
                    httpStatusCode: statusCode);
            }

            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    throw new ApiException(
                        $"Unexpected response shape from API (HTTP {statusCode}).",
                        httpStatusCode: statusCode);
                }

                bool isSuccess = root.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.True;
                if (!isSuccess || statusCode >= 400)
                {
                    ThrowForError(root, statusCode);
                }

                // Clone so the element survives disposal of the JsonDocument.
                return (root.Clone(), statusCode);
            }
        }

        private static void ThrowForError(JsonElement root, int statusCode)
        {
            string message = root.TryGetProperty("msg", out var msgEl) && msgEl.ValueKind == JsonValueKind.String
                ? msgEl.GetString()!
                : $"API request failed (HTTP {statusCode}).";

            string? errorCode = root.TryGetProperty("error_code", out var ecEl) && ecEl.ValueKind == JsonValueKind.String
                ? ecEl.GetString()
                : null;

            var data = ToDictionary(root);

            switch (errorCode)
            {
                case "ALREADY_PAID":
                    throw new AlreadyPaidException(message, errorCode, statusCode, data);
                case "CREDIT_EXHAUSTED":
                    throw new CreditExhaustedException(message, errorCode, statusCode, data);
            }

            if (statusCode == 401 || statusCode == 403)
            {
                throw new AuthenticationException(message, errorCode, statusCode, data);
            }

            throw new ApiException(message, errorCode, statusCode, data);
        }

        private static IReadOnlyDictionary<string, object?> ToDictionary(JsonElement obj)
        {
            var dict = new Dictionary<string, object?>();
            if (obj.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in obj.EnumerateObject())
                {
                    dict[prop.Name] = JsonToObject(prop.Value);
                }
            }
            return dict;
        }

        private static object? JsonToObject(JsonElement el)
        {
            switch (el.ValueKind)
            {
                case JsonValueKind.String: return el.GetString();
                case JsonValueKind.True: return true;
                case JsonValueKind.False: return false;
                case JsonValueKind.Null: return null;
                case JsonValueKind.Number:
                    return el.TryGetInt64(out var l) ? l : (object)el.GetDouble();
                case JsonValueKind.Object:
                    return ToDictionary(el);
                case JsonValueKind.Array:
                    var list = new List<object?>();
                    foreach (var item in el.EnumerateArray()) list.Add(JsonToObject(item));
                    return list;
                default:
                    return el.ToString();
            }
        }

        public void Dispose()
        {
            if (_ownsHttpClient)
            {
                _http.Dispose();
            }
        }
    }
}
