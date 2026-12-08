namespace OutWit.Shared.Intelligence.Providers.Model
{
    /// <summary>
    /// Why a request did not reach an answer, in vendor-neutral terms.
    /// </summary>
    public enum IntelligenceTransportErrorCode
    {
        /// <summary>
        /// No usable key, model or connection: nothing was sent.
        /// </summary>
        NotConfigured,

        /// <summary>
        /// The service refused the key (401, 403).
        /// </summary>
        AccessDenied,

        /// <summary>
        /// The service refused the request (other 4xx).
        /// </summary>
        Rejected,

        /// <summary>
        /// The service asked to slow down (429), after every retry.
        /// </summary>
        Throttled,

        /// <summary>
        /// The service failed or was overloaded (5xx), after every retry.
        /// </summary>
        Unavailable,

        /// <summary>
        /// The connection failed, after every retry.
        /// </summary>
        Network,

        /// <summary>
        /// The request took longer than the connection allows (or the service said 408).
        /// </summary>
        Timeout
    }
}
