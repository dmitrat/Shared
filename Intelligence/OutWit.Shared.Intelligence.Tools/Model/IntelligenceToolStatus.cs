namespace OutWit.Shared.Intelligence.Tools.Model
{
    /// <summary>
    /// How a call ended.
    /// </summary>
    public enum IntelligenceToolStatus
    {
        /// <summary>
        /// The tool ran and answered.
        /// </summary>
        Succeeded,

        /// <summary>
        /// The tool, the host's policy or the application refused the call, in words for the caller.
        /// </summary>
        Refused,

        /// <summary>
        /// The arguments are not what the tool takes; nothing ran.
        /// </summary>
        InvalidArguments,

        /// <summary>
        /// No such tool here, or not now; nothing ran.
        /// </summary>
        NotAvailable,

        /// <summary>
        /// The state the call was meant for has changed; nothing ran.
        /// </summary>
        StaleContext,

        /// <summary>
        /// The host's policy requires a person's approval first; nothing ran.
        /// </summary>
        ApprovalRequired,

        /// <summary>
        /// The call was cancelled; what it did before that is the tool's to say.
        /// </summary>
        Cancelled,

        /// <summary>
        /// The tool failed; its words, if any, are the host's choice.
        /// </summary>
        Failed,

        /// <summary>
        /// The call may have had its effect and the answer was lost: reconcile before calling again.
        /// </summary>
        OutcomeUnknown
    }
}
