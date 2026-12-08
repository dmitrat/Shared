namespace OutWit.Shared.Intelligence.Providers.Model
{
    /// <summary>
    /// Who speaks in a message of a conversation. Instructions are the request's own, never a message.
    /// </summary>
    public enum IntelligenceRole
    {
        /// <summary>
        /// The person, or the host speaking for them.
        /// </summary>
        User,

        /// <summary>
        /// The model.
        /// </summary>
        Assistant,

        /// <summary>
        /// The answers of the tools the model called.
        /// </summary>
        Tool
    }
}
