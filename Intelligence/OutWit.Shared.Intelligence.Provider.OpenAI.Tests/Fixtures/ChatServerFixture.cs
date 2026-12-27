using System.Net;
using System.Text;
using System.Text.Json;

namespace OutWit.Shared.Intelligence.Provider.OpenAI.Tests.Fixtures
{
    /// <summary>
    /// Plays a Chat Completions service: records each request and answers from a script, one entry a request; the
    /// last entry repeats. An entry is a status with a body and an optional Retry-After, or a dropped connection.
    /// </summary>
    internal sealed class ChatServerFixture : HttpMessageHandler
    {
        #region Fields

        private readonly List<(HttpStatusCode, string, int?, bool, DateTimeOffset?)> m_script = [];

        #endregion

        #region Functions

        public static string Answer(string? content = """{"queries":["SQLite .NET"]}""", string finish = "stop", string? refusal = null)
        {
            var message = new Dictionary<string, object?> { ["role"] = "assistant", ["content"] = content };
            if (refusal is not null)
                message["refusal"] = refusal;
            return JsonSerializer.Serialize(new
            {
                id = "chatcmpl-1", model = "observed-model",
                choices = new[] { new { index = 0, message, finish_reason = finish } },
                usage = new { prompt_tokens = 42, completion_tokens = 17, total_tokens = 59 }
            });
        }

        public ChatServerFixture Then(HttpStatusCode status, string body, int? retryAfterSeconds = null)
        {
            m_script.Add((status, body, retryAfterSeconds, false, null));
            return this;
        }

        public ChatServerFixture ThenRetryAt(HttpStatusCode status, string body, DateTimeOffset retryAt)
        {
            m_script.Add((status, body, null, false, retryAt));
            return this;
        }

        public ChatServerFixture ThenDrop()
        {
            m_script.Add((HttpStatusCode.OK, string.Empty, null, true, null));
            return this;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Url = request.RequestUri;
            RequestJson = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Method = request.Method;
            Requests.Add(RequestJson);
            Authorization = request.Headers.Authorization is { } authorization ? authorization.Scheme + " " + authorization.Parameter : null;
            if (Hang)
                await Task.Delay(Timeout.Infinite, cancellationToken);
            var entry = m_script.Count == 0 ? (HttpStatusCode.OK, Answer(), (int?)null, false, (DateTimeOffset?)null) : m_script.Count > 1 ? Take() : m_script[0];
            if (entry.Item4)
                throw new HttpRequestException("connection dropped");
            var response = new HttpResponseMessage(entry.Item1) { Content = new StringContent(entry.Item2, Encoding.UTF8, "application/json") };
            if (entry.Item3 is { } seconds)
                response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(seconds));
            if (entry.Item5 is { } at)
                response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(at);
            return response;
        }

        private (HttpStatusCode, string, int?, bool, DateTimeOffset?) Take()
        {
            var entry = m_script[0];
            m_script.RemoveAt(0);
            return entry;
        }

        #endregion

        #region Properties

        public int Calls { get; private set; }

        public Uri? Url { get; private set; }

        public HttpMethod? Method { get; private set; }

        public string RequestJson { get; private set; } = string.Empty;

        public List<string> Requests { get; } = [];

        public string? Authorization { get; private set; }

        public bool Hang { get; set; }

        #endregion
    }
}
