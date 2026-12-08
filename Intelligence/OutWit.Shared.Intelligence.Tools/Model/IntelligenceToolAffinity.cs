namespace OutWit.Shared.Intelligence.Tools.Model
{
    /// <summary>
    /// Where a call must run, as the tool declares it; the host's dispatcher provides the place.
    /// </summary>
    public enum IntelligenceToolAffinity
    {
        /// <summary>
        /// Any thread.
        /// </summary>
        Any,

        /// <summary>
        /// The thread of the user interface.
        /// </summary>
        UIThread,

        /// <summary>
        /// One call at a time within its scope.
        /// </summary>
        SerializedScope,

        /// <summary>
        /// Off the user interface, possibly long.
        /// </summary>
        Background
    }
}
