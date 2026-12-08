namespace OutWit.Shared.Intelligence.Tools.Model
{
    /// <summary>
    /// What a call does in the application, as the tool declares it. A declaration, not a permission: the host's policy
    /// decides what may run.
    /// </summary>
    public enum IntelligenceToolEffect
    {
        /// <summary>
        /// Reads state; changes nothing.
        /// </summary>
        Read,

        /// <summary>
        /// Moves the user's view: a page, a selection, a route.
        /// </summary>
        Navigate,

        /// <summary>
        /// Shows something without changing what is stored: a chart, an overlay, a highlight.
        /// </summary>
        Visualize,

        /// <summary>
        /// Computes or starts work whose result is new and leaves what exists as it was.
        /// </summary>
        Compute,

        /// <summary>
        /// Adds something that persists.
        /// </summary>
        Create,

        /// <summary>
        /// Changes something that exists.
        /// </summary>
        Modify,

        /// <summary>
        /// Removes something that exists.
        /// </summary>
        Delete,

        /// <summary>
        /// Sends something beyond the application: to a server, a person, another system.
        /// </summary>
        Publish
    }
}
