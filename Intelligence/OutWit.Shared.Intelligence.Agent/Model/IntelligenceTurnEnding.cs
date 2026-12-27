namespace OutWit.Shared.Intelligence.Agent.Model
{
    /// <summary>
    /// Why a turn ended, for a host that says it in its own words. A later version may add an ending: one a host does not
    /// know is a failure.
    /// </summary>
    public enum IntelligenceTurnEnding
    {
        /// <summary>
        /// The model answered.
        /// </summary>
        Completed,

        /// <summary>
        /// The person, the host or the session cancelled the turn.
        /// </summary>
        Cancelled,

        /// <summary>
        /// The turn took longer than its budget allows.
        /// </summary>
        TimeSpent,

        /// <summary>
        /// The turn asked the model as often as its budget allows.
        /// </summary>
        ModelRoundsSpent,

        /// <summary>
        /// The turn called as many tools as its budget allows.
        /// </summary>
        ToolCallsSpent,

        /// <summary>
        /// The model did nothing but repeat its calls.
        /// </summary>
        NoProgress,

        /// <summary>
        /// The model's service could not be reached, failed, or gave no answer in time.
        /// </summary>
        Unreachable,

        /// <summary>
        /// The service refused the key, or the connection has no usable key or model.
        /// </summary>
        KeyRefused,

        /// <summary>
        /// The service does not have the model: a name it does not know, or one its server has not installed.
        /// </summary>
        ModelMissing,

        /// <summary>
        /// A limit of the service is reached: of requests, of tokens or of money. The event says when to ask again, where the
        /// service did.
        /// </summary>
        LimitReached,

        /// <summary>
        /// The service's answer could not be read.
        /// </summary>
        Unreadable,

        /// <summary>
        /// The model cannot do what the turn needs; the event says what.
        /// </summary>
        CapabilityMissing,

        /// <summary>
        /// The answer reached its output limit.
        /// </summary>
        OutputLimit,

        /// <summary>
        /// The model said nothing.
        /// </summary>
        EmptyAnswer,

        /// <summary>
        /// The model declined to answer.
        /// </summary>
        Declined,

        /// <summary>
        /// The answer was cut off.
        /// </summary>
        CutOff,

        /// <summary>
        /// The conversation no longer fits the model's context.
        /// </summary>
        ContextFull,

        /// <summary>
        /// Anything else: the host's log says what.
        /// </summary>
        Failed
    }
}
