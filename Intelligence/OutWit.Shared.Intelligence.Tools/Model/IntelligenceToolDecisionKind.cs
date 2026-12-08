namespace OutWit.Shared.Intelligence.Tools.Model
{
    /// <summary>
    /// What a host's policy decides about one call.
    /// </summary>
    public enum IntelligenceToolDecisionKind
    {
        /// <summary>
        /// The call may run.
        /// </summary>
        Allow,

        /// <summary>
        /// The call must not run.
        /// </summary>
        Deny,

        /// <summary>
        /// The call may run only after a person approves it.
        /// </summary>
        RequireApproval
    }
}
