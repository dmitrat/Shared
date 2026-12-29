using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;

namespace OutWit.Shared.Intelligence.Mcp
{
    /// <summary>
    /// A client's transport with its end in order: once the client says no more, what it asked for is still answered, for as
    /// long as the grace allows, and only then does the session end. A stream that ends says so in both directions at once;
    /// an <see cref="IntelligenceMcpBridge"/> therefore sends a last word (<see cref="LAST_WORD"/>) and goes on listening.
    /// </summary>
    internal sealed class IntelligenceMcpTransport : ITransport
    {
        #region Constants

        /// <summary>The notification that says that no more comes from the client. Between the two ends of the pipe only.</summary>
        public const string LAST_WORD = "notifications/outwit/agent_left";

        #endregion

        #region Fields

        private readonly ITransport m_transport;

        private readonly TimeSpan m_grace;

        private readonly ILogger m_logger;

        private readonly Channel<JsonRpcMessage> m_messages = Channel.CreateUnbounded<JsonRpcMessage>();

        private readonly HashSet<RequestId> m_asked = [];

        private readonly TaskCompletionSource m_answered = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private bool m_isOver;

        #endregion

        #region Constructors

        public IntelligenceMcpTransport(ITransport transport, TimeSpan grace, ILogger logger)
        {
            m_transport = transport;
            m_grace = grace;
            m_logger = logger;
        }

        #endregion

        #region Functions

        /// <summary>
        /// Carries the client's messages to the server until it says no more, and waits then until it is answered.
        /// </summary>
        /// <param name="cancellationToken">Ends it.</param>
        /// <returns>A task that ends, without an exception, when nothing is left to wait for.</returns>
        public async Task CarryAsync(CancellationToken cancellationToken)
        {
            try
            {
                await foreach (var message in m_transport.MessageReader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
                {
                    if (message is JsonRpcNotification { Method: LAST_WORD })
                        break;

                    Asked(message);
                    m_messages.Writer.TryWrite(message);
                }

                await AnsweredAsync().WaitAsync(m_grace, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The session is over.
            }
            catch (TimeoutException)
            {
                m_logger.LogInformation("an MCP client left calls behind that did not end in {Grace}: they are cancelled", m_grace);
            }
            catch (Exception exception)
            {
                m_logger.LogWarning(exception, "the input of an MCP client broke off");
            }
            finally
            {
                m_messages.Writer.TryComplete();
            }
        }

        #endregion

        #region Tools

        private void Asked(JsonRpcMessage message)
        {
            switch (message)
            {
                // A subscription is answered when it ends, which is with the session.
                case JsonRpcRequest request when request.Method != RequestMethods.SubscriptionsListen:
                    lock (m_asked)
                        m_asked.Add(request.Id);
                    break;

                // What a client cancelled is not answered.
                case JsonRpcNotification { Method: NotificationMethods.CancelledNotification } cancelled when IdOf(cancelled.Params) is { } id:
                    Answered(id);
                    break;
            }
        }

        private void Answered(RequestId id)
        {
            lock (m_asked)
            {
                m_asked.Remove(id);
                if (m_isOver && m_asked.Count == 0)
                    m_answered.TrySetResult();
            }
        }

        private Task AnsweredAsync()
        {
            lock (m_asked)
            {
                m_isOver = true;
                return m_asked.Count == 0 ? Task.CompletedTask : m_answered.Task;
            }
        }

        /// <summary>
        /// The request a client's cancellation names.
        /// </summary>
        /// <param name="parameters">What the cancellation says.</param>
        /// <returns>The request's id; null when it names none.</returns>
        internal static RequestId? IdOf(JsonNode? parameters)
        {
            if (parameters is not JsonObject members || members["requestId"] is not JsonValue id)
                return null;

            if (id.TryGetValue<long>(out var number))
                return new RequestId(number);

            return id.TryGetValue<string>(out var text) ? new RequestId(text) : null;
        }

        #endregion

        #region ITransport

        /// <inheritdoc />
        public async Task SendMessageAsync(JsonRpcMessage message, CancellationToken cancellationToken = default)
        {
            try
            {
                await m_transport.SendMessageAsync(message, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                // What could not be sent is not waited for either.
                if (message is JsonRpcResponse or JsonRpcError)
                    Answered(((JsonRpcMessageWithId)message).Id);
            }
        }

        /// <inheritdoc />
        public ValueTask DisposeAsync()
        {
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public string? SessionId => m_transport.SessionId;

        /// <inheritdoc />
        public ChannelReader<JsonRpcMessage> MessageReader => m_messages.Reader;

        #endregion
    }
}
