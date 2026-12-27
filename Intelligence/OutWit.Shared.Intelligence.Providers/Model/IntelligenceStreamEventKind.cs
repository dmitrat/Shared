namespace OutWit.Shared.Intelligence.Providers.Model
{
    /// <summary>
    /// What one event of a streamed answer says.
    /// </summary>
    public enum IntelligenceStreamEventKind
    {
        /// <summary>
        /// The answer began.
        /// </summary>
        Started,

        /// <summary>
        /// More of the answer's text.
        /// </summary>
        TextDelta,

        /// <summary>
        /// A tool call began: its id and the tool's name.
        /// </summary>
        ToolCallStarted,

        /// <summary>
        /// More of a tool call's arguments, as JSON text not yet whole.
        /// </summary>
        ToolArgumentsDelta,

        /// <summary>
        /// A tool call is whole: its arguments parse as an object.
        /// </summary>
        ToolCallCompleted,

        /// <summary>
        /// The tokens counted so far.
        /// </summary>
        UsageUpdated,

        /// <summary>
        /// The answer is whole: the event carries the response.
        /// </summary>
        Completed,

        /// <summary>
        /// The answer broke off: the event carries why.
        /// </summary>
        Failed,

        /// <summary>
        /// The server loads the model first: the answer begins once it is loaded, which may take minutes.
        /// </summary>
        ModelLoading
    }
}
