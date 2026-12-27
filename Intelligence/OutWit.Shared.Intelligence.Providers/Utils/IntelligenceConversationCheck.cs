using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Providers.Utils
{
    /// <summary>
    /// Whether a conversation is well formed before it is sent: every provider holds a request to the same rules, so a
    /// broken history fails here, in words, and never reaches a vendor as malformed protocol. A conversation begins with
    /// a person's message and ends with a person's message or the tools' answers; every tool call is answered by the
    /// message after it; a tool's name is what every vendor takes.
    /// </summary>
    public static partial class IntelligenceConversationCheck
    {
        #region Functions

        /// <summary>
        /// What is wrong with a request.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="maximumOutputTokens">The most output tokens the provider takes.</param>
        /// <returns>The first problem, in words; null when there is none.</returns>
        public static string? Problem(IntelligenceConversationRequest request, int maximumOutputTokens)
        {
            if (request is null)
                return "there is no request";

            if (request.MaximumOutputTokens < 1 || request.MaximumOutputTokens > maximumOutputTokens)
                return $"the output limit must be between 1 and {maximumOutputTokens}";

            if (!Enum.IsDefined(typeof(IntelligenceReasoning), request.Reasoning))
                return "the reasoning is not one of IntelligenceReasoning's";

            if (request.Messages.Count == 0)
                return "a conversation has at least one message";

            if (!string.IsNullOrWhiteSpace(request.AnswerSchema) && !IsWholeArguments(request.AnswerSchema))
                return "the answer's schema is not a JSON object";

            if (request.IsCompaction && (!string.IsNullOrWhiteSpace(request.AnswerSchema) || request.ToolChoice?.Kind is IntelligenceToolChoiceKind.Required or IntelligenceToolChoiceKind.Specific))
                return "a summary is asked for with a schema of the answer, or with a tool the model must call";

            return WhyNotTools(request) ?? WhyNotMessages(request.Messages, isKept: false, request.IsCompaction);
        }

        /// <summary>
        /// What is wrong with a history a conversation is to go on from: the rules of a request's messages, but that a
        /// history may be empty, may end with the model's message, and may hold parts that could not be read.
        /// </summary>
        /// <param name="history">The messages, in order.</param>
        /// <returns>The first problem, in words; null when there is none.</returns>
        public static string? HistoryProblem(IReadOnlyList<IntelligenceMessage> history)
        {
            if (history is null)
                return "there is no history";

            return history.Count == 0 ? null : WhyNotMessages(history, isKept: true, mayEndWithModel: true);
        }

        /// <summary>
        /// Whether a tool call's arguments are whole: JSON text of an object.
        /// </summary>
        /// <param name="arguments">The arguments.</param>
        /// <returns>True when they parse as an object.</returns>
        public static bool IsWholeArguments(string? arguments)
        {
            if (string.IsNullOrWhiteSpace(arguments))
                return false;

            try
            {
                using var document = JsonDocument.Parse(arguments);
                return document.RootElement.ValueKind == JsonValueKind.Object;
            }
            catch (JsonException)
            {
                return false;
            }
        }

        private static string? WhyNotTools(IntelligenceConversationRequest request)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var tool in request.Tools)
            {
                if (string.IsNullOrWhiteSpace(tool.Name))
                    return "a tool is declared without a name";

                if (!ToolName().IsMatch(tool.Name))
                    return $"the tool '{tool.Name}' has a name vendors refuse: letters, digits, '_' and '-', up to 64";

                if (!names.Add(tool.Name))
                    return $"the tool '{tool.Name}' is declared twice";

                if (!IsWholeArguments(tool.InputSchema))
                    return $"the schema of the tool '{tool.Name}' is not a JSON object";
            }

            var choice = request.ToolChoice ?? IntelligenceToolChoice.AUTO;
            if (choice.Kind is IntelligenceToolChoiceKind.Required or IntelligenceToolChoiceKind.Specific && names.Count == 0)
                return "a tool is required, and none is declared";

            if (choice.Kind == IntelligenceToolChoiceKind.Specific && !names.Contains(choice.Name))
                return $"the tool chosen, '{choice.Name}', is not declared";

            return null;
        }

        private static string? WhyNotMessages(IReadOnlyList<IntelligenceMessage> messages, bool isKept, bool mayEndWithModel)
        {
            var calls = new HashSet<string>(StringComparer.Ordinal);
            IReadOnlyList<IntelligenceToolCallPart> open = [];
            for (var index = 0; index < messages.Count; index++)
            {
                var message = messages[index];
                var at = $"message {index + 1}";
                if (!Enum.IsDefined(typeof(IntelligenceRole), message.Role))
                    return $"{at} has no role";

                if (message.Parts.Count == 0)
                    return $"{at} is empty";

                if (index == 0 && message.Role != IntelligenceRole.User)
                    return "a conversation begins with a person's message";

                if (message.SummaryTo is not null && message.Role != IntelligenceRole.User)
                    return $"{at} is a summary, and stands in the person's place";

                if (open.Count > 0 && message.Role != IntelligenceRole.Tool)
                    return $"{at} comes before the tools answered the calls of the message before it";

                switch (message.Role)
                {
                    case IntelligenceRole.User:
                        if (message.Parts.Any(part => part is not (IntelligenceTextPart or IntelligenceImagePart) && !(isKept && part is IntelligenceUnreadPart)))
                            return $"{at}, a person's, holds what only a model or a tool may say";
                        break;

                    case IntelligenceRole.Assistant:
                        if (message.Parts.Any(part => part is not (IntelligenceTextPart or IntelligenceToolCallPart) && !(isKept && part is IntelligenceUnreadPart)))
                            return $"{at}, the model's, holds what only a person or a tool may say";

                        foreach (var call in message.ToolCalls)
                        {
                            if (string.IsNullOrWhiteSpace(call.CallId) || !calls.Add(call.CallId))
                                return $"{at} has a tool call without an id of its own";

                            if (!IsWholeArguments(call.Arguments))
                                return $"{at} has a tool call whose arguments are not a JSON object";
                        }

                        open = message.ToolCalls;
                        continue;

                    case IntelligenceRole.Tool:
                        if (WhyNotAnswers(message, open, at) is { } why)
                            return why;
                        break;
                }

                open = [];
            }

            if (open.Count > 0)
                return $"the conversation leaves the call '{open[0].CallId}' unanswered";

            // The model's message last is a prefill, which not every model takes: the model is asked after a person or
            // the tools.
            if (!mayEndWithModel && messages[^1].Role == IntelligenceRole.Assistant)
                return "a conversation ends with a person's message or the tools' answers, not the model's";

            return null;
        }

        private static string? WhyNotAnswers(IntelligenceMessage message, IReadOnlyList<IntelligenceToolCallPart> open, string at)
        {
            if (message.Parts.Any(part => part is not IntelligenceToolResultPart))
                return $"{at}, the tools', holds what is not a tool's answer";

            var answered = message.Parts.OfType<IntelligenceToolResultPart>().Select(part => part.CallId).ToList();
            if (answered.Distinct(StringComparer.Ordinal).Count() != answered.Count)
                return $"{at} answers one call twice";

            if (answered.FirstOrDefault(id => open.All(call => !string.Equals(call.CallId, id, StringComparison.Ordinal))) is { } stranger)
                return $"{at} answers the call '{stranger}', which the message before it did not make";

            if (open.FirstOrDefault(call => !answered.Contains(call.CallId, StringComparer.Ordinal)) is { } unanswered)
                return $"{at} leaves the call '{unanswered.CallId}' unanswered";

            return null;
        }

        // What every vendor takes as a tool's name.
        [GeneratedRegex(@"^[a-zA-Z0-9_-]{1,64}\z")]
        private static partial Regex ToolName();

        #endregion
    }
}
