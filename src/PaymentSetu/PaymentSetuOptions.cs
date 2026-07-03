using System;
using PaymentSetu.Exceptions;

namespace PaymentSetu
{
    /// <summary>
    /// Configuration for <see cref="PaymentSetuClient"/>.
    /// </summary>
    public sealed class PaymentSetuOptions
    {
        public const string DefaultBaseUrl = "https://paymentsetu.com/api";

        /// <summary>Base API URL. Defaults to <see cref="DefaultBaseUrl"/>.</summary>
        public string BaseUrl { get; set; } = DefaultBaseUrl;

        /// <summary>
        /// Secret used to verify webhooks. Defaults to the API key when null.
        /// </summary>
        public string? WebhookSecret { get; set; }

        /// <summary>Request timeout. Defaults to 30 seconds.</summary>
        public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);

        internal void Validate()
        {
            if (string.IsNullOrWhiteSpace(BaseUrl))
            {
                throw new ConfigurationException("BaseUrl cannot be empty.");
            }

            if (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out _))
            {
                throw new ConfigurationException("BaseUrl must be a valid absolute URL.");
            }

            if (Timeout <= TimeSpan.Zero)
            {
                throw new ConfigurationException("Timeout must be a positive duration.");
            }
        }

        internal string NormalizedBaseUrl => BaseUrl.TrimEnd('/');
    }
}
