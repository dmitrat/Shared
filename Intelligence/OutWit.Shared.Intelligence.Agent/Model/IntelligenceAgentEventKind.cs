namespace OutWit.Shared.Intelligence.Agent.Model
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
        /// The call goes to the host's dispatcher, which may still refuse it, or ask for an approval.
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
        TurnFailed,

        /// <summary>
        /// The answer the person may have read as it came is taken back: the event's text stands in its place, or, with none,
        /// the model answers once more.
        /// </summary>
        AnswerReplaced,

        /// <summary>
        /// The model's server loads the model before it can answer, which may take minutes; the turn's clock stands until the
        /// answer begins.
        /// </summary>
        ModelLoading,

        /// <summary>
        /// The model asks the person: the event carries the question, and the turn waits for the answer.
        /// </summary>
        QuestionAsked,

        /// <summary>
        /// The person answered, or gave no answer: then the event carries none.
        /// </summary>
        QuestionAnswered,

        /// <summary>
        /// Words said while the turn ran reach the model: the event carries them. The answer said before them, if one was,
        /// stays; the model's next words answer these.
        /// </summary>
        WordsAdded
    }
}
