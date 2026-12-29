using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;

namespace OutWit.Shared.Intelligence.Mcp
{
    /// <summary>
    /// What an agent asked for and is not answered yet, of whom it asked it, and what it said of itself: enough for the program
    /// and its <see cref="IntelligenceMcpStandIn"/> to take over from each other without the agent greeting anybody again.
    /// </summary>
    internal sealed class IntelligenceMcpAsked
    {
        #region Constants

        private const string VERSION = "protocolVersion";

        #endregion

        #region Fields

        private readonly object m_lock = new();

        private readonly Dictionary<RequestId, Question> m_questions = [];

        private readonly Dictionary<RequestId, byte[]> m_subscriptions = [];

        private JsonNode? m_greeting;

        private JsonRpcMessage? m_spareWelcome;

        private string? m_version;

        private bool m_isGreeted;

        #endregion

        #region Functions

        /// <summary>
        /// Takes down a message of the agent.
        /// </summary>
        /// <param name="message">The message; null for what is none.</param>
        /// <param name="line">The line it came as.</param>
        /// <param name="isProgramThere">Whether it goes to the program.</param>
        /// <returns>Whether the stand-in has to hear it in either case.</returns>
        public bool Hear(JsonRpcMessage? message, byte[] line, bool isProgramThere)
        {
            lock (m_lock)
            {
                switch (message)
                {
                    case JsonRpcRequest { Method: RequestMethods.SubscriptionsListen } request:
                        m_subscriptions[request.Id] = line;
                        return true;

                    case JsonRpcRequest request:
                        m_questions[request.Id] = new Question(request, isProgramThere);
                        if (request.Method != RequestMethods.Initialize)
                            return false;

                        m_greeting = request.Params?.DeepClone();
                        return true;

                    case JsonRpcNotification { Method: NotificationMethods.InitializedNotification }:
                        m_isGreeted = true;
                        return true;

                    case JsonRpcNotification { Method: NotificationMethods.CancelledNotification } cancelled when IntelligenceMcpTransport.IdOf(cancelled.Params) is { } id:
                        m_questions.Remove(id);
                        return m_subscriptions.Remove(id);

                    default:
                        return false;
                }
            }
        }

        /// <summary>
        /// Whether something said to the agent reaches it. An answer does from the one that was asked. Of subscriptions it is the
        /// stand-in that speaks, for they outlive the program.
        /// </summary>
        /// <param name="message">What is said; null for what is no message.</param>
        /// <param name="isOfProgram">Whether the program says it.</param>
        /// <returns>True when it goes to the agent.</returns>
        public bool IsPassed(JsonRpcMessage? message, bool isOfProgram)
        {
            if (message is JsonRpcNotification { Method: NotificationMethods.SubscriptionsAcknowledgedNotification })
                return !isOfProgram;

            if (message is not (JsonRpcResponse or JsonRpcError))
                return true;

            lock (m_lock)
            {
                var id = ((JsonRpcMessageWithId)message).Id;
                if (!m_questions.TryGetValue(id, out var question))
                    return false;

                var isWelcome = question.Request.Method == RequestMethods.Initialize;
                if (question.IsOfProgram != isOfProgram)
                {
                    if (isWelcome && !isOfProgram)
                        m_spareWelcome = message;

                    return false;
                }

                if (isWelcome && message is JsonRpcResponse { Result: JsonObject welcome })
                    m_version = welcome[VERSION]?.GetValue<string>();

                m_questions.Remove(id);
                return true;
            }
        }

        /// <summary>
        /// What a program that comes is told of the agent.
        /// </summary>
        /// <param name="id">The id its greeting gets.</param>
        /// <returns>
        /// The agent's greeting, in the revision agreed on, which need not be the agent's first wish: null when there was none;
        /// whether the agent is past it; and its subscriptions.
        /// </returns>
        public (JsonRpcRequest? Greeting, bool IsGreeted, IReadOnlyList<byte[]> Subscriptions) Introduction(RequestId id)
        {
            lock (m_lock)
            {
                var greeting = m_version is null ? null : m_greeting?.DeepClone();
                if (greeting is not null)
                    greeting[VERSION] = m_version;

                return (greeting is null ? null : new JsonRpcRequest { Id = id, Method = RequestMethods.Initialize, Params = greeting }, m_isGreeted, m_subscriptions.Values.ToList());
            }
        }

        /// <summary>
        /// The program is gone: what it was asked is the stand-in's to answer.
        /// </summary>
        /// <returns>The requests, and what the stand-in said to the agent's greeting, if it did.</returns>
        public (IReadOnlyList<JsonRpcRequest> Requests, JsonRpcMessage? Welcome) HandOver()
        {
            lock (m_lock)
            {
                var left = m_questions.Values.Where(question => question.IsOfProgram).Select(question => question.Request).ToList();
                foreach (var request in left)
                    m_questions[request.Id] = new Question(request, false);

                return (left, m_spareWelcome);
            }
        }

        #endregion

        #region Properties

        /// <summary>Whether the stand-in still has something to answer.</summary>
        public bool IsStandInAsked
        {
            get
            {
                lock (m_lock)
                    return m_questions.Values.Any(question => !question.IsOfProgram);
            }
        }

        /// <summary>Whether the agent is far enough to be told of anything.</summary>
        public bool IsThere
        {
            get
            {
                lock (m_lock)
                    return m_isGreeted || m_subscriptions.Count > 0;
            }
        }

        #endregion

        #region Nested

        /// <summary>A request that is not answered yet, and whether it was put to the program.</summary>
        private sealed record Question(JsonRpcRequest Request, bool IsOfProgram);

        #endregion
    }
}
