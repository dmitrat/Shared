namespace OutWit.Shared.Intelligence.Providers.Model
{
    /// <summary>
    /// What an endpoint and model may be able to do in a conversation.
    /// </summary>
    public enum IntelligenceCapability
    {
        /// <summary>
        /// Messages in turn.
        /// </summary>
        Conversation,

        /// <summary>
        /// An answer told as it comes.
        /// </summary>
        Streaming,

        /// <summary>
        /// Calls of declared tools.
        /// </summary>
        ToolCalling,

        /// <summary>
        /// Several tool calls in one answer.
        /// </summary>
        ParallelToolCalls,

        /// <summary>
        /// Requiring, forbidding or naming the tool to call.
        /// </summary>
        ToolChoice,

        /// <summary>
        /// A final answer held to a JSON schema.
        /// </summary>
        StructuredOutput,

        /// <summary>
        /// A schema for the final answer and tools in one request.
        /// </summary>
        StructuredOutputWithTools,

        /// <summary>
        /// Images in the person's messages.
        /// </summary>
        VisionInput,

        /// <summary>
        /// Images in the answers of tools.
        /// </summary>
        ImageToolResults,

        /// <summary>
        /// Summing up a conversation's messages itself, for a later request to go on from.
        /// </summary>
        Compaction,

        /// <summary>
        /// Searching itself among tools the model is not told of at once.
        /// </summary>
        DeferredTools
    }
}
