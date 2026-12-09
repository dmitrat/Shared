using OutWit.Shared.Intelligence.Agent.Model;

namespace OutWit.Shared.Intelligence.Agent.Interfaces
{
    /// <summary>
    /// Opens agent sessions over the host's tools: one registry, one dispatcher, one policy for every session and for
    /// every other front.
    /// </summary>
    public interface IIntelligenceAgentRuntime
    {
        /// <summary>
        /// Opens a session.
        /// </summary>
        /// <param name="options">What it is opened with; the session keeps a copy.</param>
        /// <returns>The session.</returns>
        /// <exception cref="System.ArgumentNullException">The options, their provider or their budget are missing.</exception>
        /// <exception cref="System.ArgumentOutOfRangeException">A limit of the budget cannot hold (a turn of no model request, a negative count).</exception>
        IIntelligenceAgentSession OpenSession(IntelligenceAgentSessionOptions options);
    }
}
