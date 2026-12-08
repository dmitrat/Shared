using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace OutWit.Shared.Intelligence.Providers
{
    /// <summary>
    /// Whether a conversation is well formed before it is sent: every provider holds a request to the same rules, so a
    /// broken history fails here, in words, and never reaches a vendor as malformed protocol.
    /// </summary>
    public static class IntelligenceConversationCheck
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

            return WhyNotTools(request) ?? WhyNotMessages(request.Messages);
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

        private static string? WhyNotMessages(IReadOnlyList<IntelligenceMessage> messages)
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

                if (open.Count > 0 && message.Role != IntelligenceRole.Tool)
                    return $"{at} comes before the tools answered the calls of the message before it";

                switch (message.Role)
                {
                    case IntelligenceRole.User:
                        if (message.Parts.Any(part => part is not (IntelligenceTextPart or IntelligenceImagePart)))
                            return $"{at}, a person's, holds what only a model or a tool may say";
                        break;

                    case IntelligenceRole.Assistant:
                        if (message.Parts.Any(part => part is not (IntelligenceTextPart or IntelligenceToolCallPart)))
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

        #endregion
    }
}
