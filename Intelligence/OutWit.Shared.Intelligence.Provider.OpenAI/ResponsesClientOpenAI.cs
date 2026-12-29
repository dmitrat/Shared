using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Provider.OpenAI
{
    /// <summary>
    /// Conversations with OpenAI's own service over its Responses API: its present models take tools nowhere else. A request
    /// is asked again in two cases, both told by the refusal's code: an effort the model does not take, and earlier
    /// reasoning the service does not take back.
    /// </summary>
    internal sealed class ResponsesClientOpenAI
    {
        #region Constants

        private const string RESPONSES = "/responses";

        private const string EFFORT = "reasoning.effort";

        private const string UNSUPPORTED_VALUE = "unsupported_value";

        private const string UNSUPPORTED_PARAMETER = "unsupported_parameter";

        private const string LOST_REASONING = "invalid_encrypted_content";

        #endregion

        #region Fields

        private readonly TransportOpenAI m_transport;

        private readonly string m_url;

        private readonly bool m_isCached;

        private readonly ILogger m_logger;

        // Per model, which of the least efforts it took: it is asked with that one from then on.
        private readonly ConcurrentDictionary<string, int> m_least = new(StringComparer.Ordinal);

        #endregion

        #region Constructors

        /// <summary>
        /// Creates the client of one connection.
        /// </summary>
        /// <param name="transport">The connection's HTTP.</param>
        /// <param name="baseUrl">The service's base URL.</param>
        /// <param name="isCached">Whether the service may keep what the next request begins with.</param>
        /// <param name="logger">Takes what is asked again, and why.</param>
        public ResponsesClientOpenAI(TransportOpenAI transport, string baseUrl, bool isCached, ILogger logger)
        {
            m_transport = transport;
            m_url = baseUrl + RESPONSES;
            m_isCached = isCached;
            m_logger = logger;
        }

        #endregion

        #region Functions

        /// <summary>
        /// Asks for an answer and reads it whole.
        /// </summary>
        /// <param name="request">The request, checked.</param>
        /// <param name="model">The model it goes to.</param>
        /// <param name="cancellationToken">Cancels the request.</param>
        public async Task<IntelligenceConversationResponse> ConverseAsync(IntelligenceConversationRequest request, string model, CancellationToken cancellationToken)
        {
            var (response, isDropped) = await AskAsync(request, model, isStreamed: false, async body =>
                ResponsesWireOpenAI.Response(await m_transport.PostAsync(request.Label, m_url, body, cancellationToken).ConfigureAwait(false), request.Label)).ConfigureAwait(false);
            response.IsContinuationDropped = isDropped;
            return response;
        }

        /// <summary>
        /// Asks for an answer and tells it as it comes.
        /// </summary>
        /// <param name="request">The request, checked.</param>
        /// <param name="model">The model it goes to.</param>
        /// <param name="cancellationToken">Cancels the request.</param>
        public async IAsyncEnumerable<IntelligenceStreamEvent> StreamAsync(IntelligenceConversationRequest request, string model, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            var (reader, isDropped) = await AskAsync(request, model, isStreamed: true, async body =>
            {
                var answer = await m_transport.OpenStreamAsync(request.Label, m_url, body, cancellationToken).ConfigureAwait(false);
                return await ResponsesStreamReaderOpenAI.BeginAsync(answer, request, m_transport, m_logger, cancellationToken).ConfigureAwait(false);
            }).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                await foreach (var item in reader.ReadAsync().ConfigureAwait(false))
                {
                    if (item.Response is { } response)
                        response.IsContinuationDropped = isDropped;

                    yield return item;
                }
            }
        }

        // Asks, and asks again where the refusal says what to change. Nothing of an answer has come by then.
        private async Task<(T Answer, bool IsDropped)> AskAsync<T>(IntelligenceConversationRequest request, string model, bool isStreamed, Func<string, Task<T>> ask)
        {
            var isLeast = request.Reasoning == IntelligenceReasoning.None;
            var efforts = isLeast ? IntelligenceProviderOpenAI.LEAST_EFFORTS
                : [request.Reasoning == IntelligenceReasoning.Default ? null : IntelligenceProviderOpenAI.EffortOf(request.Reasoning)];
            var step = isLeast && m_least.TryGetValue(model, out var known) ? known : 0;
            var isBare = false;
            while (true)
            {
                try
                {
                    var answer = await ask(ResponsesWireOpenAI.Body(request, model, efforts[step], m_isCached, isStreamed, !isBare)).ConfigureAwait(false);
                    if (isLeast)
                        m_least[model] = step;

                    return (answer, isBare);
                }
                catch (IntelligenceTransportException exception) when (!isBare && exception.ServiceCode == LOST_REASONING && ResponsesWireOpenAI.HasReasoning(request))
                {
                    isBare = true;
                    m_logger.LogWarning("The service did not take back the model's earlier reasoning; the turn is asked again without it");
                }
                catch (IntelligenceTransportException exception) when (IsEffortRefused(exception) && step + 1 < efforts.Length)
                {
                    // A model that does not think takes no effort at all, and says so of the parameter, not of its value.
                    var next = exception.ServiceCode == UNSUPPORTED_PARAMETER ? efforts.Length - 1 : step + 1;
                    m_logger.LogInformation("The model {Model} does not take the effort {Effort}; asked again with {Next}", model, efforts[step], efforts[next]);
                    step = next;
                }
            }
        }

        private static bool IsEffortRefused(IntelligenceTransportException exception)
        {
            return exception is { ServiceParameter: EFFORT, ServiceCode: UNSUPPORTED_VALUE or UNSUPPORTED_PARAMETER };
        }

        #endregion
    }
}
