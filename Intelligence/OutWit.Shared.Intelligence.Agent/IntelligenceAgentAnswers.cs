using System.Collections.Generic;
using System.Text;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Agent
{
    /// <summary>
    /// What the model is told of its calls' ends, within the turn's budget: the answer's parts in their order, or how the
    /// call ended and why. Text past the limit is cut and says so; an image past it is not sent, and its description stands
    /// in its place.
    /// </summary>
    internal sealed class IntelligenceAgentAnswers
    {
        #region Fields

        private readonly IntelligenceAgentBudget m_budget;

        private int m_images;

        private long m_bytes;

        #endregion

        #region Constructors

        public IntelligenceAgentAnswers(IntelligenceAgentBudget budget)
        {
            m_budget = budget;
        }

        #endregion

        #region Functions

        /// <summary>
        /// The answer to a call.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <param name="result">How it ended.</param>
        /// <returns>The answer, as the history keeps it.</returns>
        public IntelligenceToolResultPart Of(IntelligenceToolCallPart call, IntelligenceToolResult result)
        {
            if (!result.IsSucceeded)
                return new IntelligenceToolResultPart(call.CallId, IntelligenceAgentTurn.Cut($"{result.Status}: {result.Message}", m_budget.MaximumToolResultCharacters), isError: true);

            var content = new List<IntelligencePart>();
            var words = new StringBuilder();
            var room = m_budget.MaximumToolResultCharacters;
            var (images, bytes) = (0, 0L);
            foreach (var part in result.Parts)
            {
                if (part is not IntelligenceToolImagePart image)
                {
                    words.Append(part switch
                    {
                        IntelligenceToolJsonPart json => json.Value.GetRawText(),
                        IntelligenceToolTextPart text => text.Text,
                        _ => string.Empty
                    });
                    continue;
                }

                if (WhyNot(image, images, bytes) is { } why)
                {
                    words.Append($"[image not sent, {why}: {image.Description}]");
                    continue;
                }

                Say(content, words, ref room);
                content.Add(new IntelligenceImagePart(image.MediaType, image.Data) { Description = image.Description });
                images++;
                bytes += image.Data.Length;
                m_images++;
                m_bytes += image.Data.Length;
            }

            if (words.Length > 0 || content.Count == 0)
                Say(content, words, ref room);

            return new IntelligenceToolResultPart(call.CallId, content);
        }

        // The words so far, as far as there is room for them.
        private static void Say(List<IntelligencePart> content, StringBuilder words, ref int room)
        {
            if (words.Length == 0 && content.Count > 0)
                return;

            var text = words.ToString();
            words.Clear();
            if (text.Length > 0 || content.Count == 0)
                content.Add(new IntelligenceTextPart(IntelligenceAgentTurn.Cut(text, room)));

            room -= System.Math.Min(room, text.Length);
        }

        private string? WhyNot(IntelligenceToolImagePart image, int images, long bytes)
        {
            if (images >= m_budget.MaximumToolResultImages || bytes + image.Data.Length > m_budget.MaximumToolResultImageBytes)
                return "the answer's limit is reached";

            return m_images >= m_budget.MaximumTurnImages || m_bytes + image.Data.Length > m_budget.MaximumTurnImageBytes ? "the turn's limit is reached" : null;
        }

        #endregion
    }
}
