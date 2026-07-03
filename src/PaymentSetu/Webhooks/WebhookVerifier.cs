using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PaymentSetu.Exceptions;

namespace PaymentSetu.Webhooks
{
    /// <summary>
    /// Verifies incoming PaymentSetu webhooks and turns them into
    /// <see cref="WebhookEvent"/> objects.
    ///
    /// The signature is computed as:
    ///   HMAC-SHA256("{timestamp}.{raw_payload}", secret)
    /// where <c>secret</c> is your API key, exactly as documented.
    /// </summary>
    /// <example>
    /// var verifier = new WebhookVerifier(apiKey);
    /// var evt = verifier.ConstructEvent(rawBody, signatureHeader, timestampHeader);
    /// </example>
    public sealed class WebhookVerifier
    {
        public const string HeaderSignature = "X-PaymentSetu-Signature";
        public const string HeaderTimestamp = "X-PaymentSetu-Timestamp";

        private readonly byte[] _secret;

        /// <summary>
        /// Maximum webhook age (in seconds) before rejection as a possible
        /// replay. Set to 0 to disable the timestamp check.
        /// </summary>
        public int ToleranceSeconds { get; }

        public WebhookVerifier(string secret, int toleranceSeconds = 300)
        {
            if (string.IsNullOrEmpty(secret))
            {
                throw new WebhookSignatureException("Webhook secret cannot be empty.");
            }
            _secret = Encoding.UTF8.GetBytes(secret);
            ToleranceSeconds = toleranceSeconds;
        }

        /// <summary>Compute the expected hex signature for a payload/timestamp pair.</summary>
        public string ComputeSignature(string payload, string timestamp)
        {
            var message = Encoding.UTF8.GetBytes(timestamp + "." + payload);
            using var hmac = new HMACSHA256(_secret);
            var hash = hmac.ComputeHash(message);
            return ToHex(hash);
        }

        /// <summary>Verify a webhook without throwing.</summary>
        public bool IsValid(string payload, string? signature, string? timestamp)
        {
            if (string.IsNullOrEmpty(signature) || string.IsNullOrEmpty(timestamp))
            {
                return false;
            }
            if (ToleranceSeconds > 0 && !IsTimestampFresh(timestamp!))
            {
                return false;
            }
            var expected = ComputeSignature(payload, timestamp!);
            return FixedTimeEquals(expected, signature!);
        }

        /// <summary>
        /// Verify a webhook and return the parsed event.
        /// </summary>
        /// <exception cref="WebhookSignatureException">If verification fails.</exception>
        public WebhookEvent ConstructEvent(string payload, string? signature, string? timestamp)
        {
            if (string.IsNullOrEmpty(signature))
            {
                throw new WebhookSignatureException("Missing webhook signature header.");
            }
            if (string.IsNullOrEmpty(timestamp))
            {
                throw new WebhookSignatureException("Missing webhook timestamp header.");
            }
            if (ToleranceSeconds > 0 && !IsTimestampFresh(timestamp!))
            {
                throw new WebhookSignatureException(
                    "Webhook timestamp is outside the allowed tolerance (possible replay attack).");
            }

            var expected = ComputeSignature(payload, timestamp!);
            if (!FixedTimeEquals(expected, signature!))
            {
                throw new WebhookSignatureException("Webhook signature verification failed.");
            }

            try
            {
                using var doc = JsonDocument.Parse(payload);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    throw new WebhookSignatureException("Webhook payload is not a JSON object.");
                }
            }
            catch (JsonException)
            {
                throw new WebhookSignatureException("Webhook payload is not valid JSON.");
            }

            return WebhookEvent.FromJson(payload);
        }

        private bool IsTimestampFresh(string timestamp)
        {
            if (!long.TryParse(timestamp, out var ts))
            {
                return false;
            }
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var age = now - ts;
            return age <= ToleranceSeconds && age >= -ToleranceSeconds;
        }

        /// <summary>
        /// Constant-time comparison of two ASCII/hex strings. Returns false
        /// (without leaking per-character timing) when lengths differ.
        /// </summary>
        private static bool FixedTimeEquals(string a, string b)
        {
            var ba = Encoding.UTF8.GetBytes(a);
            var bb = Encoding.UTF8.GetBytes(b);
#if NET6_0_OR_GREATER
            return CryptographicOperations.FixedTimeEquals(ba, bb);
#else
            if (ba.Length != bb.Length)
            {
                return false;
            }
            int diff = 0;
            for (int i = 0; i < ba.Length; i++)
            {
                diff |= ba[i] ^ bb[i];
            }
            return diff == 0;
#endif
        }

        private static string ToHex(byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (var b in bytes)
            {
                sb.Append(b.ToString("x2"));
            }
            return sb.ToString();
        }
    }
}
