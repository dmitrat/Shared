using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using OutWit.Shared.Intelligence.Http;
using OutWit.Shared.Intelligence.Providers.Interfaces;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Provider.Ollama
{
    /// <summary>
    /// The HTTP of one connection to an Ollama server, with what it says in its refusals.
    /// </summary>
    internal sealed class TransportOllama : HttpTransport
    {
        #region Constants

        // The server runs a model with one of two engines, and each says it in its own words: "request (18921 tokens)
        // exceeds the available context size (2048 tokens), try increasing it", and "the prompt is longer than the context
        // length currently available to the model; ..."
        private static readonly string[] TOO_LONG = ["context size", "context length"];

        // "model 'gemma4:31b' not found"
        private const string MODEL = "model";

        private const string NOT_FOUND = "not found";

        #endregion

        #region Constructors

        public TransportOllama(IntelligenceConnection connection, IIntelligenceKeySource keys, HttpClient client, ILogger logger,
            Func<TimeSpan, CancellationToken, Task> delay, int maximumResponseBytes)
            : base(connection, keys, client, logger, delay, maximumResponseBytes)
        {
        }

        #endregion

        #region Functions

        /// <inheritdoc />
        protected override HttpRefusal RefusalOf(HttpStatusCode status, string error)
        {
            if (status == HttpStatusCode.BadRequest && TOO_LONG.Any(words => error.ContainsWords(words)))
                return HttpRefusal.ContextFull;

            return status == HttpStatusCode.NotFound && error.ContainsWords(MODEL) && error.ContainsWords(NOT_FOUND) ? HttpRefusal.ModelMissing : HttpRefusal.Other;
        }

        #endregion
    }
}
