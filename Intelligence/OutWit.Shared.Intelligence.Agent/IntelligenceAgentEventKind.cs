namespace OutWit.Shared.Intelligence.Agent
{
    /// <summary>
    /// What an agent's event says. A turn has exactly one terminal event: TurnCompleted, TurnCancelled or TurnFailed.
    /// </summary>
    public enum IntelligenceAgentEventKind
    {
        /// <summary>
        /// A turn began.
        /// </summary>
        TurnStarted,

        /// <summary>
        /// The application's state was read for the turn.
        /// </summary>
        ContextCaptured,

        /// <summary>
        /// The model is asked.
        /// </summary>
        ModelRequestStarted,

        /// <summary>
        /// More of the model's text.
        /// </summary>
        TextDelta,

        /// <summary>
        /// The model called a tool.
        /// </summary>
        ToolProposed,

        /// <summary>
        /// A call waits for a person's approval.
        /// </summary>
        ApprovalRequested,

        /// <summary>
        /// The person decided.
        /// </summary>
        ApprovalResolved,

        /// <summary>
        /// A tool runs.
        /// </summary>
        ToolStarted,

        /// <summary>
        /// A running tool said how far it has come.
        /// </summary>
        ToolProgress,

        /// <summary>
        /// A tool's call ended: the event carries its result.
        /// </summary>
        ToolCompleted,

        /// <summary>
        /// The turn ended with the model's answer.
        /// </summary>
        TurnCompleted,

        /// <summary>
        /// The turn was cancelled.
        /// </summary>
        TurnCancelled,

        /// <summary>
        /// The turn ended without an answer: the event says why.
        /// </summary>
        TurnFailed
    }
}
