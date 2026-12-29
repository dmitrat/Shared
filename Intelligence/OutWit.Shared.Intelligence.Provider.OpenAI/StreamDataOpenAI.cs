using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Provider.OpenAI
{
    /// <summary>
    /// What came of a stream of server-sent events: the data of one event, or why no more can be read.
    /// </summary>
    /// <param name="Text">The event's data; empty when the stream broke.</param>
    /// <param name="Error">What broke the stream; null when nothing did.</param>
    /// <param name="IsUnreadable">Whether a line or the whole stream went over its bound.</param>
    internal readonly record struct StreamDataOpenAI(string Text, IntelligenceTransportErrorCode? Error = null, bool IsUnreadable = false);
}
