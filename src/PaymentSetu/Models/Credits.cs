using System.Collections.Generic;
using System.Text.Json;

namespace PaymentSetu.Models
{
    /// <summary>Snapshot of the account's credit balance and subscription state.</summary>
    public sealed class Credits
    {
        public long RemainingCredits { get; }
        public long TotalCredits { get; }
        public long UsedCredits { get; }
        public string? SubscriptionStatus { get; }
        public string? ExpiresAt { get; }

        public Credits(
            long remainingCredits,
            long totalCredits,
            long usedCredits,
            string? subscriptionStatus,
            string? expiresAt)
        {
            RemainingCredits = remainingCredits;
            TotalCredits = totalCredits;
            UsedCredits = usedCredits;
            SubscriptionStatus = subscriptionStatus;
            ExpiresAt = expiresAt;
        }

        public bool IsActive => SubscriptionStatus == "active";

        public bool HasCredits => RemainingCredits > 0;

        /// <summary>Build from the <c>credits</c> object of a check-credits response.</summary>
        internal static Credits FromJson(JsonElement credits)
        {
            return new Credits(
                GetLong(credits, "remaining_credits"),
                GetLong(credits, "total_credits"),
                GetLong(credits, "used_credits"),
                GetString(credits, "subscription_status"),
                GetString(credits, "expires_at"));
        }

        private static long GetLong(JsonElement obj, string name)
        {
            if (obj.TryGetProperty(name, out var el))
            {
                if (el.ValueKind == JsonValueKind.Number && el.TryGetInt64(out var n))
                {
                    return n;
                }
                if (el.ValueKind == JsonValueKind.String && long.TryParse(el.GetString(), out var s))
                {
                    return s;
                }
            }
            return 0;
        }

        private static string? GetString(JsonElement obj, string name)
        {
            if (obj.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String)
            {
                return el.GetString();
            }
            return null;
        }
    }
}
