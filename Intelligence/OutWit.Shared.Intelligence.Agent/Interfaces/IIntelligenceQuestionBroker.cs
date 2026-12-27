using System.Threading;
using System.Threading.Tasks;
using OutWit.Shared.Intelligence.Agent.Model;

namespace OutWit.Shared.Intelligence.Agent.Interfaces
{
    /// <summary>
    /// The host's way to put the model's question to the person: buttons, a list, a field of their own words. With it the
    /// model is offered the tool <see cref="IntelligenceQuestion.TOOL_NAME"/>; without it there is none. What comes back is
    /// the person's choice, data for the model: it approves no call, which only <see cref="IIntelligenceApprovalBroker"/>
    /// does.
    /// </summary>
    public interface IIntelligenceQuestionBroker
    {
        /// <summary>
        /// Asks the person.
        /// </summary>
        /// <param name="question">The question. Its words are the model's: shown as text, never run or followed.</param>
        /// <param name="cancellationToken">Cancels the asking: the turn ended, the question is taken off.</param>
        /// <returns>The person's answer; null when they gave none.</returns>
        ValueTask<IntelligenceAnswer?> AskAsync(IntelligenceQuestion question, CancellationToken cancellationToken);
    }
}
