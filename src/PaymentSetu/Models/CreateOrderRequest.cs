using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using PaymentSetu.Exceptions;

namespace PaymentSetu.Models
{
    /// <summary>
    /// Fluent builder + validator for the "create order" payload.
    ///
    /// Amounts are handled in paisa (the smallest currency unit): 100 = ₹1,
    /// matching the API. Use <see cref="FromRupees"/> to work in rupees.
    /// </summary>
    /// <example>
    /// var req = new CreateOrderRequest("ORD123", 10000, "https://site/success")
    ///     .SetCustomerName("John Doe")
    ///     .SetCustomerEmail("john@example.com");
    /// </example>
    public sealed class CreateOrderRequest
    {
        private static readonly Regex EmailRegex =
            new Regex(@"^[^\s@]+@[^\s@]+\.[^\s@]+$", RegexOptions.Compiled);

        private static readonly Regex MobileRegex =
            new Regex(@"^\d{10}$", RegexOptions.Compiled);

        public string OrderId { get; set; }

        /// <summary>Amount in paisa (100 = ₹1).</summary>
        public long Amount { get; set; }

        public string RedirectUrl { get; set; }

        public string? CustomerName { get; set; }
        public string? CustomerEmail { get; set; }
        public string? CustomerMobile { get; set; }
        public string? Remarks { get; set; }

        public CreateOrderRequest(string orderId, long amount, string redirectUrl)
        {
            OrderId = orderId;
            Amount = amount;
            RedirectUrl = redirectUrl;
        }

        /// <summary>
        /// Convenience constructor accepting an amount in rupees
        /// (e.g. 100.50m for ₹100.50).
        /// </summary>
        public static CreateOrderRequest FromRupees(string orderId, decimal rupees, string redirectUrl)
        {
            var paisa = (long)Math.Round(rupees * 100m, MidpointRounding.AwayFromZero);
            return new CreateOrderRequest(orderId, paisa, redirectUrl);
        }

        public CreateOrderRequest SetCustomerName(string? name) { CustomerName = name; return this; }
        public CreateOrderRequest SetCustomerEmail(string? email) { CustomerEmail = email; return this; }
        public CreateOrderRequest SetCustomerMobile(string? mobile) { CustomerMobile = mobile; return this; }
        public CreateOrderRequest SetRemarks(string? remarks) { Remarks = remarks; return this; }

        /// <summary>
        /// Validate and convert to the request body expected by the API.
        /// </summary>
        /// <exception cref="ValidationException">If any parameter is invalid.</exception>
        public IDictionary<string, object> ToPayload()
        {
            if (string.IsNullOrWhiteSpace(OrderId))
            {
                throw new ValidationException("OrderId is required and cannot be empty.");
            }

            if (Amount <= 0)
            {
                throw new ValidationException("Amount must be a positive integer in paisa (100 = ₹1).");
            }

            if (string.IsNullOrWhiteSpace(RedirectUrl) ||
                !Uri.TryCreate(RedirectUrl, UriKind.Absolute, out _))
            {
                throw new ValidationException("RedirectUrl is required and must be a valid absolute URL.");
            }

            if (!string.IsNullOrEmpty(CustomerEmail) && !EmailRegex.IsMatch(CustomerEmail!))
            {
                throw new ValidationException("CustomerEmail must be a valid email address.");
            }

            if (!string.IsNullOrEmpty(CustomerMobile) && !MobileRegex.IsMatch(CustomerMobile!))
            {
                throw new ValidationException("CustomerMobile must be a 10-digit number.");
            }

            var payload = new Dictionary<string, object>
            {
                ["order_id"] = OrderId,
                ["amount"] = Amount,
                ["redirect_url"] = RedirectUrl,
            };

            if (!string.IsNullOrEmpty(CustomerName)) payload["customer_name"] = CustomerName!;
            if (!string.IsNullOrEmpty(CustomerEmail)) payload["customer_email"] = CustomerEmail!;
            if (!string.IsNullOrEmpty(CustomerMobile)) payload["customer_mobile"] = CustomerMobile!;
            if (!string.IsNullOrEmpty(Remarks)) payload["remarks"] = Remarks!;

            return payload;
        }
    }
}
