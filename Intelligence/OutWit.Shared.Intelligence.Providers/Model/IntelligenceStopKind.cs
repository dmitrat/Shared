namespace OutWit.Shared.Intelligence.Providers.Model
{
    /// <summary>
    /// Why a model stopped, in vendor-neutral terms.
    /// </summary>
    public enum IntelligenceStopKind
    {
        /// <summary>
        /// The model finished its answer.
        /// </summary>
        Complete,

        /// <summary>
        /// The answer reached the request's output limit.
        /// </summary>
        OutputLimit,

        /// <summary>
        /// The model or the service declined to answer.
        /// </summary>
        Refused,

        /// <summary>
        /// The model stopped for any other reason; the answer is not to be trusted as complete.
        /// </summary>
        Incomplete
    }
}
