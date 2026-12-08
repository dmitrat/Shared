using System;
using System.Net.Http;
using System.Threading;

namespace OutWit.Shared.Intelligence.Provider.OpenAI
{
    /// <summary>
    /// A successful answer of the service, before it is read, with the timeout of the attempt that got it.
    /// </summary>
    internal sealed class AnswerOpenAI : IDisposable
    {
        #region Constructors

        public AnswerOpenAI(HttpResponseMessage response, CancellationTokenSource timeout)
        {
            Response = response;
            Timeout = timeout;
        }

        #endregion

        #region IDisposable

        public void Dispose()
        {
            Response.Dispose();
            Timeout.Dispose();
        }

        #endregion

        #region Properties

        /// <summary>The answer.</summary>
        public HttpResponseMessage Response { get; }

        /// <summary>The attempt's timeout: reading the answer goes on under it.</summary>
        public CancellationTokenSource Timeout { get; }

        #endregion
    }
}
