using System;

namespace OutWit.Shared.Intelligence.Tools.Interfaces
{
    /// <summary>
    /// What measures a call's time, told while a person is asked: their time is theirs, and neither the call's own limit
    /// nor the turn's runs meanwhile. Given by the one who makes the call; a tool reaches it through
    /// <c>IntelligenceToolInvocation.PersonIsAsked</c>.
    /// </summary>
    public interface IIntelligencePersonTime
    {
        /// <summary>
        /// Says that a person is asked from now on.
        /// </summary>
        /// <returns>What to dispose once they answered, or are no longer asked.</returns>
        IDisposable PersonIsAsked();
    }
}
