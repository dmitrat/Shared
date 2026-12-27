namespace OutWit.Shared.Intelligence.Providers.Model
{
    /// <summary>
    /// Why a model stopped answering in a conversation.
    /// </summary>
    public enum IntelligenceConversationStopKind
    {
        /// <summary>
        /// It finished its answer.
        /// </summary>
        Complete,

        /// <summary>
        /// It called tools and waits for their answers: no final answer yet.
        /// </summary>
        ToolCalls,

        /// <summary>
        /// It reached the output limit.
        /// </summary>
        OutputLimit,

        /// <summary>
        /// It declined to answer.
        /// </summary>
        Refused,

        /// <summary>
        /// It stopped for any other reason, or the answer was cut off.
        /// </summary>
        Incomplete,

        /// <summary>
        /// The conversation filled the model's context before the answer ended.
        /// </summary>
        ContextFull
    }
}
