using System.Net;
using System.Text;
using System.Text.Json;

namespace OutWit.Shared.Intelligence.Provider.Anthropic.Tests.Fixtures
{
    /// <summary>
    /// Plays the Messages API: records what it was sent and answers from the test's settings.
    /// </summary>
    internal sealed class HttpMessageHandlerFixture : HttpMessageHandler
    {
        #region Functions

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Url = request.RequestUri;
            RequestJson = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Urls.Add(request.RequestUri?.PathAndQuery ?? string.Empty);
            ApiKey = request.Headers.TryGetValues("x-api-key", out var keys) ? keys.Single() : string.Empty;
            Authorization = request.Headers.Authorization is { } authorization ? authorization.Scheme + " " + authorization.Parameter : string.Empty;
            Beta = request.Headers.TryGetValues("anthropic-beta", out var betas) ? string.Join(",", betas) : string.Empty;
            Requests.Add(RequestJson);
            Version = request.Headers.TryGetValues("anthropic-version", out var versions) ? versions.Single() : string.Empty;
            if (Hang)
                await Task.Delay(Timeout.Infinite, cancellationToken);
            if (Answers.Count > 0)
            {
                var (answered, words) = Answers.Dequeue();
                return Waiting(new HttpResponseMessage(answered) { Content = new StringContent(words, Encoding.UTF8, answered == HttpStatusCode.OK ? ContentType : "application/json") });
            }

            var blocks = Enumerable.Repeat(new { type = "text", text = StructuredJson }, TextBlocks).ToArray();
            var body = RawResponse ?? JsonSerializer.Serialize(new
            {
                model = "observed-claude-model", stop_reason = StopReason, content = blocks,
                usage = new { input_tokens = 42, output_tokens = 17 }
            });
            var status = StatusSequence.Count > 0 ? StatusSequence.Dequeue() : Status;
            if (status != HttpStatusCode.OK && RawResponse is null)
                body = """{"type":"error","error":{"type":"overloaded_error","message":"Overloaded"}}""";
            return Waiting(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, status == HttpStatusCode.OK ? ContentType : "application/json") });
        }

        private HttpResponseMessage Waiting(HttpResponseMessage response)
        {
            if (RetryAfter is { } wait && !response.IsSuccessStatusCode)
                response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(wait);

            return response;
        }

        #endregion

        #region Properties

        public int Calls { get; private set; }

        public Uri? Url { get; private set; }

        public string RequestJson { get; private set; } = string.Empty;

        public List<string> Requests { get; } = [];

        public List<string> Urls { get; } = [];

        public TimeSpan? RetryAfter { get; set; }

        public string Beta { get; private set; } = string.Empty;

        public string ApiKey { get; private set; } = string.Empty;

        public string Version { get; private set; } = string.Empty;

        public string Authorization { get; private set; } = string.Empty;

        public string StructuredJson { get; set; } = """{"queries":["SQLite .NET"]}""";

        public string StopReason { get; set; } = "end_turn";

        public int TextBlocks { get; set; } = 1;

        public bool Hang { get; set; }

        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

        public string? RawResponse { get; set; }

        public string ContentType { get; set; } = "application/json";

        public Queue<HttpStatusCode> StatusSequence { get; } = new();

        /// <summary>
        /// What is answered first, each once, before the settings above say it.
        /// </summary>
        public Queue<(HttpStatusCode Status, string Body)> Answers { get; } = new();

        #endregion
    }
}
