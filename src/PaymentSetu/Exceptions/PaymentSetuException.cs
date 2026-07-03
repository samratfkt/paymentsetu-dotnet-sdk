using System;

namespace PaymentSetu.Exceptions
{
    /// <summary>
    /// Base class for every exception thrown by the SDK. Catch this type to
    /// handle any SDK-related failure in one place.
    /// </summary>
    public class PaymentSetuException : Exception
    {
        public PaymentSetuException(string message) : base(message) { }

        public PaymentSetuException(string message, Exception innerException)
            : base(message, innerException) { }
    }

    /// <summary>
    /// Thrown when the SDK is misconfigured (e.g. a missing/malformed API key).
    /// </summary>
    public class ConfigurationException : PaymentSetuException
    {
        public ConfigurationException(string message) : base(message) { }
    }

    /// <summary>
    /// Thrown when request parameters fail client-side validation, before any
    /// network call is made.
    /// </summary>
    public class ValidationException : PaymentSetuException
    {
        public ValidationException(string message) : base(message) { }
    }

    /// <summary>
    /// Thrown when the HTTP request could not be completed at all (DNS failure,
    /// timeout, connection reset, unreadable response). No valid API response
    /// was received, so the outcome of the operation is unknown.
    /// </summary>
    public class NetworkException : PaymentSetuException
    {
        public NetworkException(string message) : base(message) { }

        public NetworkException(string message, Exception innerException)
            : base(message, innerException) { }
    }

    /// <summary>
    /// Thrown when PaymentSetu returns a business/API error (a response was
    /// received but <c>status</c> was false, or the HTTP status code indicated
    /// failure). Inspect <see cref="ErrorCode"/> and <see cref="ResponseData"/>.
    /// </summary>
    public class ApiException : PaymentSetuException
    {
        /// <summary>Machine-readable error code returned by the API, if any.</summary>
        public string? ErrorCode { get; }

        /// <summary>HTTP status code of the response (0 if unknown).</summary>
        public int HttpStatusCode { get; }

        /// <summary>Full decoded response body.</summary>
        public System.Collections.Generic.IReadOnlyDictionary<string, object?> ResponseData { get; }

        public ApiException(
            string message,
            string? errorCode = null,
            int httpStatusCode = 0,
            System.Collections.Generic.IReadOnlyDictionary<string, object?>? responseData = null)
            : base(message)
        {
            ErrorCode = errorCode;
            HttpStatusCode = httpStatusCode;
            ResponseData = responseData
                ?? new System.Collections.Generic.Dictionary<string, object?>();
        }
    }

    /// <summary>Thrown when the API rejects the credentials (typically HTTP 401/403).</summary>
    public class AuthenticationException : ApiException
    {
        public AuthenticationException(
            string message, string? errorCode = null, int httpStatusCode = 0,
            System.Collections.Generic.IReadOnlyDictionary<string, object?>? responseData = null)
            : base(message, errorCode, httpStatusCode, responseData) { }
    }

    /// <summary>Thrown when creating an order whose order id was already paid (<c>ALREADY_PAID</c>).</summary>
    public class AlreadyPaidException : ApiException
    {
        public AlreadyPaidException(
            string message, string? errorCode = null, int httpStatusCode = 0,
            System.Collections.Generic.IReadOnlyDictionary<string, object?>? responseData = null)
            : base(message, errorCode, httpStatusCode, responseData) { }
    }

    /// <summary>Thrown when the account is out of credits (<c>CREDIT_EXHAUSTED</c>).</summary>
    public class CreditExhaustedException : ApiException
    {
        public CreditExhaustedException(
            string message, string? errorCode = null, int httpStatusCode = 0,
            System.Collections.Generic.IReadOnlyDictionary<string, object?>? responseData = null)
            : base(message, errorCode, httpStatusCode, responseData) { }
    }

    /// <summary>
    /// Thrown when a webhook cannot be verified: missing/invalid signature,
    /// missing timestamp, a timestamp outside the allowed tolerance (possible
    /// replay), or an unparseable payload.
    /// </summary>
    public class WebhookSignatureException : PaymentSetuException
    {
        public WebhookSignatureException(string message) : base(message) { }
    }
}
