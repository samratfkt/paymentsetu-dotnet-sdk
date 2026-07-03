using System.Collections.Generic;

namespace PaymentSetu.Models
{
    /// <summary>Result of a successful "create order" call.</summary>
    public sealed class OrderResponse
    {
        /// <summary>The hosted payment page URL to redirect the customer to.</summary>
        public string PaymentUrl { get; }

        /// <summary>Raw decoded response, for forward-compatibility.</summary>
        public IReadOnlyDictionary<string, object?> Raw { get; }

        public OrderResponse(string paymentUrl, IReadOnlyDictionary<string, object?> raw)
        {
            PaymentUrl = paymentUrl;
            Raw = raw;
        }
    }
}
