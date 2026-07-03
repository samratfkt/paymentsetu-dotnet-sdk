using System.Collections.Generic;
using System.Text.Json;

namespace PaymentSetu.Webhooks
{
    /// <summary>Typed accessor over a verified webhook payload.</summary>
    public sealed class WebhookEvent
    {
        private readonly IReadOnlyDictionary<string, JsonElement> _data;

        internal WebhookEvent(IReadOnlyDictionary<string, JsonElement> data)
        {
            _data = data;
        }

        public string? OrderId => GetString("order_id");

        /// <summary>Amount in paisa (100 = ₹1).</summary>
        public long? Amount
        {
            get
            {
                if (_data.TryGetValue("amount", out var el))
                {
                    if (el.ValueKind == JsonValueKind.Number && el.TryGetInt64(out var n)) return n;
                    if (el.ValueKind == JsonValueKind.String && long.TryParse(el.GetString(), out var s)) return s;
                }
                return null;
            }
        }

        public string? Status => GetString("status");

        public bool IsSuccessful => Status == "success";

        public string? CustomerName => GetString("customer_name");
        public string? CustomerEmail => GetString("customer_email");
        public string? CustomerMobile => GetString("customer_mobile");
        public string? CustomerUpiId => GetString("customer_upi_id");

        /// <summary>Bank/UPI transaction reference (UTR).</summary>
        public string? TxnUtr => GetString("txn_utr");

        public string? TxnTime => GetString("txn_time");
        public string? Remark => GetString("remark");

        /// <summary>Access any raw field by its API name.</summary>
        public bool TryGetRaw(string key, out JsonElement value) => _data.TryGetValue(key, out value);

        private string? GetString(string name)
        {
            if (_data.TryGetValue(name, out var el))
            {
                switch (el.ValueKind)
                {
                    case JsonValueKind.Null:
                    case JsonValueKind.Undefined:
                        return null;
                    case JsonValueKind.String:
                        return el.GetString();
                    default:
                        return el.ToString();
                }
            }
            return null;
        }

        internal static WebhookEvent FromJson(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var dict = new Dictionary<string, JsonElement>();
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                // Clone so the value survives disposal of the JsonDocument.
                dict[prop.Name] = prop.Value.Clone();
            }
            return new WebhookEvent(dict);
        }
    }
}
