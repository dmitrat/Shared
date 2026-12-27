using System.Linq;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Agent
{
    /// <summary>
    /// How many tokens something takes, before a service has counted it: guessed from its characters, rather too many than
    /// too few.
    /// </summary>
    internal static class IntelligenceAgentSize
    {
        #region Constants

        // English is nearer to four, other languages and JSON to two or three.
        private const int CHARACTERS_OF_A_TOKEN = 3;

        private const int TOKENS_OF_AN_IMAGE = 1000;

        #endregion

        #region Functions

        /// <summary>
        /// A message's.
        /// </summary>
        /// <param name="message">The message.</param>
        /// <returns>The tokens.</returns>
        public static int Of(IntelligenceMessage message)
        {
            return message.Parts.Sum(Of);
        }

        /// <summary>
        /// Those of what every request holds beside its messages: the instructions and the tools the model is told of.
        /// </summary>
        /// <param name="request">A request.</param>
        /// <returns>The tokens.</returns>
        public static int Beside(IntelligenceConversationRequest request)
        {
            return Of(request.Instructions.Length + request.Tools.Where(tool => !tool.IsDeferred).Sum(tool => tool.Name.Length + tool.Description.Length + tool.InputSchema.Length));
        }

        private static int Of(IntelligencePart part)
        {
            return part switch
            {
                IntelligenceTextPart text => Of(text.Text.Length),
                IntelligenceToolCallPart call => Of(call.Name.Length + call.Arguments.Length),
                IntelligenceToolResultPart result => result.Content.Sum(Of),
                IntelligenceImagePart => TOKENS_OF_AN_IMAGE,
                _ => 0
            };
        }

        private static int Of(int characters)
        {
            return (characters + CHARACTERS_OF_A_TOKEN - 1) / CHARACTERS_OF_A_TOKEN;
        }

        #endregion
    }
}
