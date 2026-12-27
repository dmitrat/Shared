using System.Net;
using System.Text;
using System.Text.Json;
using OutWit.Shared.Intelligence.Providers;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Provider.Ollama.Tests.Fixtures
{
    /// <summary>
    /// Plays an Ollama server: its models, those in memory, what it says of one, and a conversation answered from a script,
    /// one entry a request; the last entry repeats. The answers have the shape a server of version 0.40.26 gave.
    /// </summary>
    internal sealed class OllamaServerFixture : HttpMessageHandler
    {
        #region Constants

        public const string SEES_AND_CALLS = """
            {"capabilities":["completion","vision","tools","thinking"],"thinking":{"values":[false,true],"default":true},
             "model_info":{"general.architecture":"gemma4","gemma4.context_length":262144}}
            """;

        #endregion

        #region Fields

        private readonly List<(HttpStatusCode Status, string Body)> m_script = [];

        #endregion

        #region Functions

        public static string Answer(string content = "Fine.", string? thinking = null, string? calls = null, string reason = "stop", int output = 17)
        {
            var more = (thinking is null ? "" : $",\"thinking\":{JsonSerializer.Serialize(thinking)}") + (calls is null ? "" : $",\"tool_calls\":{calls}");
            return $$"""{"model":"gemma4:12b","message":{"role":"assistant","content":{{JsonSerializer.Serialize(content)}}{{more}}},"done":true,"done_reason":"{{reason}}","prompt_eval_count":42,"prompt_eval_cached_count":30,"eval_count":{{output}}}""";
        }

        public IntelligenceProviderOllama Provider(IntelligenceConnection? connection = null, string? key = null, LoggerFixture? logger = null)
        {
            return new IntelligenceProviderOllama(connection ?? new IntelligenceConnection { ModelId = "gemma4:12b", MaximumRetries = 0 },
                key is null ? IntelligenceKeySourceFixed.NONE : new IntelligenceKeySourceFixed(key), new HttpClient(this) { Timeout = Timeout.InfiniteTimeSpan }, logger, (_, _) => Task.CompletedTask,
                IntelligenceProviderOllama.MAXIMUM_RESPONSE_BYTES);
        }

        public OllamaServerFixture Then(string body, HttpStatusCode status = HttpStatusCode.OK)
        {
            m_script.Add((status, body));
            return this;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            Paths.Add(path);
            Server = request.RequestUri.GetLeftPart(UriPartial.Authority);
            Authorization = request.Headers.Authorization?.ToString();
            if (IsAway)
                throw new HttpRequestException("connection refused");

            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            var (status, text) = path switch
            {
                "/api/tags" => Tags,
                "/api/ps" => Loaded,
                "/api/show" => Show,
                "/api/chat" => await ChatAsync(body, cancellationToken),
                _ => (HttpStatusCode.NotFound, "404 page not found")
            };
            return new HttpResponseMessage(status) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
        }

        private async Task<(HttpStatusCode, string)> ChatAsync(string body, CancellationToken cancellationToken)
        {
            Chats.Add(JsonDocument.Parse(body).RootElement);
            await Task.Delay(Thinks, cancellationToken);
            if (m_script.Count == 0)
                return (HttpStatusCode.OK, Answer());

            var entry = m_script[0];
            if (m_script.Count > 1)
                m_script.RemoveAt(0);

            return entry;
        }

        #endregion

        #region Properties

        public (HttpStatusCode Status, string Body) Tags { get; set; } = (HttpStatusCode.OK, """
            {"models":[
            {"name":"qwen3:4b","model":"qwen3:4b","size":2497293931,"details":{"family":"qwen3","context_length":262144},"capabilities":["completion","tools","thinking"]},
            {"name":"gemma4:12b","model":"gemma4:12b","size":8021618941,"details":{"family":"gemma4","context_length":131072},"capabilities":["completion","vision","tools","thinking"]},
            {"name":"gpt-oss:120b-cloud","model":"gpt-oss:120b-cloud","remote_model":"gpt-oss:120b","remote_host":"https://ollama.com:443","size":384,"details":{},"capabilities":["completion","tools"]},
            {"name":"words:latest","model":"words:latest","size":100,"details":{"context_length":512},"capabilities":["embedding"]}]}
            """);

        public (HttpStatusCode Status, string Body) Loaded { get; set; } = (HttpStatusCode.OK, """{"models":[{"name":"gemma4:12b","model":"gemma4:12b","context_length":4096}]}""");

        public (HttpStatusCode Status, string Body) Show { get; set; } = (HttpStatusCode.OK, SEES_AND_CALLS);

        public bool IsAway { get; set; }

        /// <summary>How long the server takes before its answer begins.</summary>
        public TimeSpan Thinks { get; set; }

        public List<string> Paths { get; } = [];

        public List<JsonElement> Chats { get; } = [];

        public string? Server { get; private set; }

        public string? Authorization { get; private set; }

        #endregion
    }
}
