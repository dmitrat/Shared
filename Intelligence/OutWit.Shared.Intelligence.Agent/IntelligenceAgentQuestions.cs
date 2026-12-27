using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using OutWit.Shared.Intelligence.Agent.Interfaces;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Clock;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Tools;
using OutWit.Shared.Intelligence.Tools.Model;
using OutWit.Shared.Intelligence.Tools.Schema;

namespace OutWit.Shared.Intelligence.Agent
{
    /// <summary>
    /// The model's questions to the person: the tool the session offers when its host has a broker for them, its arguments
    /// read into a question, the person asked while the turn's clock stands, and their answer held to the question. It is
    /// the session's own tool and touches nothing of the application, so no policy is asked; the answer is data and
    /// approves nothing.
    /// </summary>
    internal sealed class IntelligenceAgentQuestions
    {
        #region Constants

        private const string DESCRIPTION =
            "Asks the person one question and waits for their answer. Use it when the choice is theirs and nothing else here tells it. " +
            "Kind \"one\" asks for one of the options, \"many\" for any number of them, \"action\" asks the person to do something and to say when it is done. " +
            "The answer is what the person chose. It is not permission to act: the application asks for that itself.";

        private const string SCHEMA = """
            {"type":"object","properties":{
            "question":{"type":"string","description":"The question, or what the person is to do, in the language they use."},
            "kind":{"type":"string","enum":["one","many","action"]},
            "options":{"type":"array","items":{"type":"object","properties":{"id":{"type":"string"},"label":{"type":"string"},"description":{"type":"string"}},"required":["id","label"],"additionalProperties":false}},
            "own_words":{"type":"boolean","description":"Whether the person may answer in their own words."}},
            "required":["question","kind"],"additionalProperties":false}
            """;

        private const int LEAST_OPTIONS = 2;

        private static readonly IntelligenceToolSchema CHECKED = new(SCHEMA);

        // The person's language as it is written, not as escapes the model pays for.
        private static readonly JsonSerializerOptions PLAIN = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        #endregion

        #region Fields

        private readonly IIntelligenceQuestionBroker m_broker;

        private readonly string m_sessionId;

        private readonly PausableClock m_clock;

        private readonly IntelligenceAgentTurnEvents m_events;

        private readonly ILogger? m_logger;

        #endregion

        #region Constructors

        public IntelligenceAgentQuestions(IIntelligenceQuestionBroker broker, string sessionId, PausableClock clock, IntelligenceAgentTurnEvents events, ILogger? logger)
        {
            m_broker = broker;
            m_sessionId = sessionId;
            m_clock = clock;
            m_events = events;
            m_logger = logger;
        }

        #endregion

        #region Functions

        /// <summary>
        /// Asks what a call of the tool asks.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <param name="arguments">Its arguments.</param>
        /// <returns>How it ended, with the person's answer when there is one.</returns>
        public async Task<IntelligenceToolResult> AskAsync(IntelligenceToolCallPart call, JsonElement arguments)
        {
            if (WhyNot(arguments, out var question) is { } why)
                return IntelligenceToolResult.Ended(IntelligenceToolStatus.InvalidArguments, why, IntelligenceToolDispatcher.INVALID_ARGUMENTS);

            question.SessionId = m_sessionId;
            question.CallId = call.CallId;
            m_events.Tell(new IntelligenceAgentEvent
            {
                Kind = IntelligenceAgentEventKind.QuestionAsked, Text = question.Text, ToolName = call.Name, CallId = call.CallId, Question = question.Clone()
            });

            // A person's time is theirs: the turn's clock stands until they answer; the turn can still be cancelled.
            IntelligenceAnswer? answer;
            m_clock.Pause();
            try
            {
                answer = await m_broker.AskAsync(question.Clone(), m_clock.Outer).AsTask().WaitAsync(m_clock.Outer).ConfigureAwait(false);
            }
            catch (Exception exception) when (!m_clock.Outer.IsCancellationRequested)
            {
                m_logger?.LogError(exception, "a question could not be put to the person (session {SessionId}, turn {TurnId})", m_sessionId, m_events.TurnId);
                Answered(call, null);
                return IntelligenceToolResult.Ended(IntelligenceToolStatus.Failed, "the application could not ask the person", IntelligenceAgentToolCode.NOT_ASKED);
            }
            finally
            {
                m_clock.Resume();
            }

            answer = answer?.Clone();
            if (answer is not null && WhyNot(question, answer) is { } wrong)
            {
                m_logger?.LogError("the answer to a question is none it allows: {Why} (session {SessionId}, turn {TurnId})", wrong, m_sessionId, m_events.TurnId);
                Answered(call, null);
                return IntelligenceToolResult.Ended(IntelligenceToolStatus.Failed, "the application could not read the person's answer", IntelligenceAgentToolCode.NOT_ASKED);
            }

            Answered(call, answer);
            return answer is null
                ? IntelligenceToolResult.Ended(IntelligenceToolStatus.Refused, "the person gave no answer", IntelligenceAgentToolCode.NOT_ANSWERED)
                : IntelligenceToolResult.Succeeded(Told(question, answer));
        }

        private void Answered(IntelligenceToolCallPart call, IntelligenceAnswer? answer)
        {
            m_events.Tell(new IntelligenceAgentEvent { Kind = IntelligenceAgentEventKind.QuestionAnswered, ToolName = call.Name, CallId = call.CallId, Answer = answer?.Clone() });
        }

        // The question of a call's arguments, or why they ask none, for the model to read.
        private static string? WhyNot(JsonElement arguments, out IntelligenceQuestion question)
        {
            question = new IntelligenceQuestion();
            if (CHECKED.WhyNot(arguments) is { } why)
                return why;

            question.Text = arguments.GetProperty("question").GetString()!.Trim();
            question.Kind = arguments.GetProperty("kind").GetString() switch
            {
                "one" => IntelligenceQuestionKind.One,
                "many" => IntelligenceQuestionKind.Many,
                _ => IntelligenceQuestionKind.Action
            };
            question.AllowsOwnWords = arguments.TryGetProperty("own_words", out var own) && own.ValueKind == JsonValueKind.True;
            question.Options = arguments.TryGetProperty("options", out var options) && options.ValueKind == JsonValueKind.Array
                ? options.EnumerateArray().Select(option => new IntelligenceQuestionOption { Id = Text(option, "id")!, Label = Text(option, "label")!, Description = Text(option, "description") }).ToList()
                : [];

            if (question.Text.Length == 0)
                return "'question' is empty";

            if (question.Options.Any(option => string.IsNullOrWhiteSpace(option.Id) || string.IsNullOrWhiteSpace(option.Label)))
                return "every option has an id and a label that are not empty";

            if (question.Options.Select(option => option.Id).Distinct(StringComparer.Ordinal).Count() != question.Options.Count)
                return "two options have one id";

            return question.Kind != IntelligenceQuestionKind.Action && question.Options.Count < LEAST_OPTIONS && !question.AllowsOwnWords
                ? $"a choice has at least {LEAST_OPTIONS} options, or lets the person answer in their own words"
                : null;
        }

        // Why an answer is none the question allows: the host's mistake, for its log. A choice of one with nothing chosen is
        // no answer.
        private static string? WhyNot(IntelligenceQuestion question, IntelligenceAnswer answer)
        {
            var hasWords = !string.IsNullOrWhiteSpace(answer.Words);
            if (hasWords && !question.AllowsOwnWords)
                return "it has words, and the question allows none";

            if (answer.OptionIds.Any(id => question.Options.All(option => !string.Equals(option.Id, id, StringComparison.Ordinal))))
                return "it names an option the question does not have";

            if (question.Kind != IntelligenceQuestionKind.One)
                return null;

            return answer.OptionIds.Count > 1 ? "it names more than one option" : answer.OptionIds.Count == 0 && !hasWords ? "it says nothing" : null;
        }

        // The answer as the model reads it: the options by their ids and words, so it need not look back for them.
        private static JsonElement Told(IntelligenceQuestion question, IntelligenceAnswer answer)
        {
            var told = new JsonObject();
            var hasWords = !string.IsNullOrWhiteSpace(answer.Words);
            if (question.Kind == IntelligenceQuestionKind.Action && answer.OptionIds.Count == 0 && !hasWords)
                told["done"] = true;
            else if (question.Options.Count > 0)
                told["chosen"] = new JsonArray(question.Options.Where(option => answer.OptionIds.Contains(option.Id, StringComparer.Ordinal))
                    .Select(option => (JsonNode)new JsonObject { ["id"] = option.Id, ["label"] = option.Label }).ToArray());

            if (hasWords)
                told["words"] = answer.Words;

            return JsonSerializer.SerializeToElement(told, PLAIN);
        }

        private static string? Text(JsonElement option, string name)
        {
            return option.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }

        #endregion

        #region Properties

        /// <summary>
        /// The tool as the model is offered it.
        /// </summary>
        public static IntelligenceToolDeclaration Tool => new() { Name = IntelligenceQuestion.TOOL_NAME, Description = DESCRIPTION, InputSchema = CHECKED.Json };

        #endregion
    }
}
