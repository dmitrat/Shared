using System.Threading;
using System.Threading.Tasks;
using OutWit.Shared.Intelligence.Agent.Model;

namespace OutWit.Shared.Intelligence.Agent.Interfaces
{
    /// <summary>
    /// The host's look at the model's answer before the turn ends with it: whether it rests on what the model read in the
    /// turn, and what the person is told when it does not. Every answer comes here, and so does a model that declined, said
    /// nothing or was cut off. A review that fails fails the turn: an answer no one looked at is not passed for one that was.
    /// </summary>
    public interface IIntelligenceAnswerReview
    {
        /// <summary>
        /// Reviews an answer. The turn's clock runs meanwhile.
        /// </summary>
        /// <param name="turn">The question, the answer, and the tool calls between them; the host's own copy.</param>
        /// <param name="cancellationToken">Ends with the turn.</param>
        /// <returns>What becomes of the answer.</returns>
        ValueTask<IntelligenceAnswerVerdict> ReviewAsync(IntelligenceTurnRecord turn, CancellationToken cancellationToken);
    }
}
