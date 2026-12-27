using System.Collections.Generic;
using System.Linq;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Agent
{
    /// <summary>
    /// What is said to the model, by the person or by the application: what begins a turn, and what is added while it runs.
    /// </summary>
    internal sealed class IntelligenceAgentWords
    {
        #region Constructors

        private IntelligenceAgentWords(string text, IReadOnlyList<IntelligenceImagePart> images, bool isFromHost)
        {
            Text = text;
            Images = images;
            IsFromHost = isFromHost;
        }

        #endregion

        #region Functions

        /// <summary>
        /// The person's.
        /// </summary>
        public static IntelligenceAgentWords Of(IntelligenceUserTurn turn)
        {
            return new IntelligenceAgentWords(turn.Text, turn.Images.Select(image => image.Clone()).ToList(), isFromHost: false);
        }

        /// <summary>
        /// The application's.
        /// </summary>
        public static IntelligenceAgentWords Of(IntelligenceHostTurn turn)
        {
            return new IntelligenceAgentWords(turn.Text, [], isFromHost: true);
        }

        /// <summary>
        /// The words as a message of the history.
        /// </summary>
        /// <param name="before">What stands before them.</param>
        /// <param name="beside">What stands between them and the images.</param>
        /// <returns>The message.</returns>
        public IntelligenceMessage Message(IntelligencePart? before = null, IntelligencePart? beside = null)
        {
            var parts = new List<IntelligencePart>();
            if (before is not null)
                parts.Add(before);
            if (!string.IsNullOrWhiteSpace(Text))
                parts.Add(new IntelligenceTextPart(Text));
            if (beside is not null)
                parts.Add(beside);

            parts.AddRange(Images);
            return new IntelligenceMessage { Role = IntelligenceRole.User, Parts = parts, IsFromHost = IsFromHost };
        }

        #endregion

        #region Properties

        public string Text { get; }

        public IReadOnlyList<IntelligenceImagePart> Images { get; }

        public bool IsFromHost { get; }

        /// <summary>
        /// Whether they say nothing: no text and no image.
        /// </summary>
        public bool IsNothing => string.IsNullOrWhiteSpace(Text) && Images.Count == 0;

        #endregion
    }
}
