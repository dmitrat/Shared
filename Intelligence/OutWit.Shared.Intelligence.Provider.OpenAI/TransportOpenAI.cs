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

namespace OutWit.Shared.Intelligence.Provider.OpenAI
{
    /// <summary>
    /// The HTTP of one connection to an OpenAI-compatible service, with what such services say in their refusals.
    /// </summary>
    internal sealed class TransportOpenAI : HttpTransport
    {
        #region Constants

        // The codes and words a request longer than the model's context is refused with: OpenAI's own, llama.cpp's, and what
        // vLLM and the servers after it say.
        private static readonly string[] TOO_LONG = ["context_length_exceeded", "exceed_context_size", "maximum context length"];

        // OpenAI's own code for a model it does not have; the compatible servers say it in words beside the model's name.
        private const string MODEL_NOT_FOUND = "model_not_found";

        private const string MODEL = "model";

        private static readonly string[] MISSING = ["not found", "does not exist", "not_found"];

        #endregion

        #region Constructors

        public TransportOpenAI(IntelligenceConnection connection, IIntelligenceKeySource keys, HttpClient client, ILogger logger,
            Func<TimeSpan, CancellationToken, Task> delay, int maximumResponseBytes)
            : base(connection, keys, client, logger, delay, maximumResponseBytes)
        {
        }

        #endregion

        #region Functions

        /// <inheritdoc />
        protected override HttpRefusal RefusalOf(HttpStatusCode status, string error)
        {
            if (status == HttpStatusCode.BadRequest && TOO_LONG.Any(error.ContainsWords))
                return HttpRefusal.ContextFull;

            // A 404 is also what an address with nothing behind it answers: only one that speaks of a model is a missing model.
            if (error.ContainsWords(MODEL_NOT_FOUND) || status == HttpStatusCode.NotFound && error.ContainsWords(MODEL) && MISSING.Any(error.ContainsWords))
                return HttpRefusal.ModelMissing;

            return HttpRefusal.Other;
        }

        #endregion
    }
}
