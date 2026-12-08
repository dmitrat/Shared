namespace OutWit.Shared.Intelligence.Tools.Model
{
    /// <summary>
    /// Whether a call may be made again after its outcome was lost.
    /// </summary>
    public enum IntelligenceToolReplay
    {
        /// <summary>
        /// It changes nothing: calling it again is harmless.
        /// </summary>
        ReadOnly,

        /// <summary>
        /// Calling it again with the same arguments has the effect of one call.
        /// </summary>
        Idempotent,

        /// <summary>
        /// Calling it again may do it twice: its outcome is reconciled, never repeated blindly.
        /// </summary>
        NonIdempotent
    }
}
